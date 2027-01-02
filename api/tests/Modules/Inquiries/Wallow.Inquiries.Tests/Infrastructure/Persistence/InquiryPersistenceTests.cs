using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Wallow.Inquiries.Application.Commands.AddInquiryComment;
using Wallow.Inquiries.Application.Commands.SubmitInquiry;
using Wallow.Inquiries.Application.Commands.UpdateInquiryStatus;
using Wallow.Inquiries.Application.EventHandlers;
using Wallow.Inquiries.Application.Queries.GetInquiries;
using Wallow.Inquiries.Application.Queries.GetInquiryById;
using Wallow.Inquiries.Application.Queries.GetInquiryComments;
using Wallow.Inquiries.Application.Queries.GetSubmittedInquiries;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Identity;
using Wallow.Tests.Common.Bases;
using Wallow.Tests.Common.Fixtures;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace Wallow.Inquiries.Tests.Infrastructure.Persistence;

[Collection("InquiriesPostgresDatabase")]
[Trait("Category", "Integration")]
public sealed class InquiryPersistenceTests(PostgresContainerFixture fixture)
    : DbContextIntegrationTestBase<InquiriesDbContext>(fixture)
{
    private readonly IDbContextOutbox _outbox = Substitute.For<IDbContextOutbox>();

    protected override bool UseMigrateAsync => true;

    protected override DbContextOptionsBuilder<InquiriesDbContext> ConfigureOptions(
        DbContextOptionsBuilder<InquiriesDbContext> builder, string connectionString) =>
        builder.UseNpgsql(connectionString, pg => pg.MigrationsHistoryTable("__EFMigrationsHistory", "inquiries"));

    [Fact]
    public async Task MigrationsAreRepeatableWithExistingRowsAndNoPendingChanges()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Inquiry inquiry = InquiryTestDatabase.NewInquiry();
        DbContext.Add(inquiry);
        await DbContext.SaveChangesAsync(ct);
        await DbContext.Database.MigrateAsync(ct);
        (await DbContext.Database.GetAppliedMigrationsAsync(ct)).Should().Contain("20260329204641_InitialCreate");
        (await DbContext.Database.GetPendingMigrationsAsync(ct)).Should().BeEmpty();
        DbContext.Database.HasPendingModelChanges().Should().BeFalse();
        (await DbContext.Inquiries.SingleAsync(ct)).Id.Should().Be(inquiry.Id);
    }

    [Fact]
    public async Task ReadsUseTenantFiltersAndPreserveBothSortOrders()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Inquiry first = InquiryTestDatabase.NewInquiry();
        first.SetCreated(DateTimeOffset.UtcNow.AddDays(-1));
        Inquiry second = InquiryTestDatabase.NewInquiry();
        DbContext.AddRange(first, second);
        await DbContext.SaveChangesAsync(ct);
        DbContext.ChangeTracker.Clear();

        (await UpdateInquiryStatusHandler.HandleAsync(new(first.Id.Value, InquiryStatus.Reviewed),
            DbContext, _outbox, TimeProvider.System, ct)).IsSuccess.Should().BeTrue();
        (await AddInquiryCommentHandler.HandleAsync(new(first.Id, "staff", "A", "visible", false),
            DbContext, _outbox, TimeProvider.System, ct)).IsSuccess.Should().BeTrue();
        (await AddInquiryCommentHandler.HandleAsync(new(first.Id, "staff", "A", "internal", true),
            DbContext, _outbox, TimeProvider.System, ct)).IsSuccess.Should().BeTrue();
        DbContext.ChangeTracker.Clear();

        GetInquiriesHandler list = new(DbContext);
        (await list.Handle(new(null), ct)).Value.Select(row => row.Id).Should().Equal(second.Id.Value, first.Id.Value);
        (await list.Handle(new(InquiryStatus.Reviewed), ct)).Value.Should().ContainSingle(row => row.Id == first.Id.Value);
        (await new GetSubmittedInquiriesHandler(DbContext).Handle(new("owner"), ct)).Value
            .Select(row => row.Id).Should().Equal(second.Id.Value, first.Id.Value);
        (await new GetInquiryByIdHandler(DbContext).Handle(new(first.Id.Value), ct)).Value.Email.Should().Be(first.Email);
        GetInquiryCommentsHandler comments = new(DbContext);
        (await comments.Handle(new(first.Id, false, "owner"), ct)).Value.Should().ContainSingle(row => !row.IsInternal);
        (await comments.Handle(new(first.Id, true, null), ct)).Value.Select(row => row.Content).Should().Equal("visible", "internal");
        DbContext.ChangeTracker.Entries().Should().BeEmpty();

        await using InquiriesDbContext other = CreateDbContextForTenant(TenantId.New());
        (await new GetInquiryByIdHandler(other).Handle(new(first.Id.Value), ct)).IsFailure.Should().BeTrue();
        (await AddInquiryCommentHandler.HandleAsync(new(first.Id, "staff", "A", "denied", false),
            other, _outbox, TimeProvider.System, ct)).IsFailure.Should().BeTrue();
        (await DbContext.InquiryComments.CountAsync(ct)).Should().Be(2);
        await _outbox.Received(2).PublishAsync(
            Arg.Is<InquiryCommentAddedEvent>(message => message.TenantId == TestTenantId.Value), Arg.Any<DeliveryOptions>());
    }

    [Fact]
    public async Task FailedEnqueueRollsBackTheSubmissionAndNeverFlushes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _outbox.When(bus => bus.PublishAsync(Arg.Any<InquirySubmittedEvent>(), Arg.Any<DeliveryOptions>()).AsTask())
            .Do(_ => throw new InvalidOperationException("enqueue failed"));

        Func<Task> submit = () => SubmitInquiryHandler.HandleAsync(
            new("Ada", "ada@example.com", "555-0100", null, null, "Design", "Flexible", "June", "Question"),
            DbContext, _outbox, new ConfigurationBuilder().Build(), TimeProvider.System, ct);
        await submit.Should().ThrowAsync<InvalidOperationException>().WithMessage("enqueue failed");
        (await DbContext.Inquiries.AnyAsync(ct)).Should().BeFalse();
        await _outbox.DidNotReceive().FlushOutgoingMessagesAsync();
    }

    [Fact]
    public async Task EmailVerificationCannotLinkAnotherTenantOrReplaceAnExistingOwner()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Inquiry unlinked = InquiryTestDatabase.NewInquiry(null);
        Inquiry linked = InquiryTestDatabase.NewInquiry("original");
        DbContext.AddRange(unlinked, linked);
        await DbContext.SaveChangesAsync(ct);
        DbContext.ChangeTracker.Clear();
        await using InquiriesDbContext other = CreateDbContextForTenant(TenantId.New());
        other.Add(InquiryTestDatabase.NewInquiry(null));
        await other.SaveChangesAsync(ct);
        other.ChangeTracker.Clear();

        EmailVerifiedEvent message = new()
        {
            Email = unlinked.Email,
            UserId = Guid.NewGuid(),
            TenantId = TestTenantId.Value,
            FirstName = "Test",
            LastName = "User"
        };
        await EmailVerifiedInquiryLinkHandler.HandleAsync(message, other, TimeProvider.System, ct);
        other.ChangeTracker.HasChanges().Should().BeFalse();
        await EmailVerifiedInquiryLinkHandler.HandleAsync(message with { TenantId = null }, DbContext, TimeProvider.System, ct);
        DbContext.ChangeTracker.HasChanges().Should().BeFalse("a person-only event cannot claim a tenant inquiry");
        await EmailVerifiedInquiryLinkHandler.HandleAsync(message, DbContext, TimeProvider.System, ct);
        await DbContext.SaveChangesAsync(ct);
        (await DbContext.Inquiries.SingleAsync(row => row.Id == unlinked.Id, ct)).SubmitterId.Should().Be(message.UserId.ToString());
        (await DbContext.Inquiries.SingleAsync(row => row.Id == linked.Id, ct)).SubmitterId.Should().Be("original");
        (await other.Inquiries.SingleAsync(ct)).SubmitterId.Should().BeNull();
    }
}
