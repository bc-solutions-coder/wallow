using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Wallow.Inquiries.Application.Commands.SubmitInquiry;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Inquiries.Infrastructure.Services;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Inquiries.Tests.Features.SubmitInquiry;

public sealed class SubmitInquiryHandlerTests
{
    [Fact]
    public async Task SubmissionReaderRejectsReplaysAfterAnAdministratorOrMailboxChange()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using InquiriesDbContext db = InquiryTestDatabase.Open();
        TenantContext tenant = new();
        tenant.SetTenant(db.CurrentTenantId);
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Inquiries:AdminEmail"] = "admin@example.org"
        }).Build();

        Inquiry inquiry = InquiryTestDatabase.NewInquiry();
        InquirySubmittedEvent message = InquirySubmittedMapper.Map(inquiry, config);
        db.Inquiries.Add(inquiry);
        db.Notices.Add(new InquiryNotice(message.EventId, db.CurrentTenantId, inquiry.Id, message.OccurredAt,
            null, null, InquirySubmittedMapper.AudienceHash(message)));
        await db.SaveChangesAsync(ct);

        DbContextOptions<InquiriesDbContext> options = (DbContextOptions<InquiriesDbContext>)db.GetService<IDbContextOptions>();
        IDbContextFactory<InquiriesDbContext> factory = Substitute.For<IDbContextFactory<InquiriesDbContext>>();
        factory.CreateDbContextAsync(ct).Returns(_ => new InquiriesDbContext(options));
        InquiryStatusReader reader = new(factory, tenant, config);
        Guid owner = db.CurrentTenantId.Value;
        (await reader.FindSubmissionAsync(owner, message.EventId, ct)).Should().NotBeNull();
        (await reader.FindSubmissionAsync(Guid.NewGuid(), message.EventId, ct)).Should().BeNull();
        config["Inquiries:AdminEmail"] = "replacement@example.org";
        (await reader.FindSubmissionAsync(owner, message.EventId, ct)).Should().BeNull();
        config["Inquiries:AdminEmail"] = message.AdminEmail;
        config["Inquiries:AdminUserIds:0"] = Guid.NewGuid().ToString();
        (await reader.FindSubmissionAsync(owner, message.EventId, ct)).Should().BeNull();
    }

    [Fact]
    public void SubmissionKeepsTheOriginalFactAndConfiguredRecipients()
    {
        Guid admin = Guid.NewGuid();
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Inquiries:AdminEmail"] = "admin@example.com",
            ["Inquiries:AdminUserIds:0"] = admin.ToString()
        }).Build();

        Inquiry inquiry = InquiryTestDatabase.NewInquiry();
        InquirySubmittedEvent message = InquirySubmittedMapper.Map(inquiry, config);
        message.AdminEmail.Should().Be("admin@example.com");
        message.AdminUserIds.Should().Equal(admin);
        message.InquiryId.Should().Be(inquiry.Id.Value);
        message.Email.Should().Be(inquiry.Email);
        message.SubmittedAt.Should().Be(inquiry.CreatedAt);
        message.EventId.Should().Be(inquiry.DomainEvents.Single().EventId);
        message.OccurredAt.Should().Be(inquiry.DomainEvents.Single().OccurredAt);
        InquirySubmittedMapper.Map(inquiry, config).EventId.Should().Be(message.EventId);
    }
}
