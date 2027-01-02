using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute.Extensions;
using Wallow.Inquiries.Application.Commands.AddInquiryComment;
using Wallow.Inquiries.Application.Commands.SubmitInquiry;
using Wallow.Inquiries.Application.Commands.UpdateInquiryStatus;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Contracts.Notifications.Email;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Infrastructure.Core.Messaging;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;
using Wolverine.Runtime;

namespace Wallow.Api.Tests.Integration.Inquiries;

[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class InquiryDeliveryTests(WallowApiFactory factory)
{
    private static readonly string Owner = TestConstants.TestTenantId.ToString("D");
    private static readonly string Product = TestConstants.TestProductId.ToString("D");

    [Fact]
    public async Task RollbackLeavesNoSubmissionOrDelivery()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using IServiceScope producer = factory.Services.CreateScope();
        using IDisposable binding = (await VerifyAsync(producer, ct))();
        InquiriesDbContext db = producer.ServiceProvider.GetRequiredService<InquiriesDbContext>();
        IWolverineRuntime runtime = producer.ServiceProvider.GetRequiredService<IWolverineRuntime>();
        HashSet<Guid> prior = (await runtime.Storage.Admin.AllIncomingAsync()).Select(item => item.Id).ToHashSet();
        string email = $"rollback-{Guid.NewGuid():N}@example.com";

        IDbContextOutbox failed = Outbox(producer, runtime);
        failed.Configure().PublishAsync(Arg.Any<InquirySubmittedEvent>(), Arg.Any<DeliveryOptions>())
            .Returns(ValueTask.FromException(new InvalidOperationException("Publish failed")));
        Func<Task> write = () => SubmitAsync(db, failed, email, ct);
        await write.Should().ThrowAsync<InvalidOperationException>().WithMessage("Publish failed");
        db.ChangeTracker.Clear();
        (await db.Inquiries.AnyAsync(row => row.Email == email, ct)).Should().BeFalse();
        (await runtime.Storage.Admin.AllIncomingAsync()).Should().NotContain(item =>
            !prior.Contains(item.Id) && item.MessageType == typeof(InquirySubmittedEvent).FullName);
    }

    [Fact]
    public async Task LosingTheProducerAfterCommitLeavesAllEightRoutesRecoverable()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string email = $"recovery-{Guid.NewGuid():N}@example.com";
        Envelope[] stored;

        // Use a separate producer host. Keep the real PostgreSQL outbox and fail only
        // the in-process dispatch after each of three successful database commits.
        await using (WebApplicationFactory<Program> host = factory.WithWebHostBuilder(_ => { }))
        {
            IWolverineRuntime runtime = host.Services.GetRequiredService<IWolverineRuntime>();
            HashSet<Guid> prior = (await runtime.Storage.Admin.AllIncomingAsync()).Select(item => item.Id).ToHashSet();
            await InterruptAsync(host, (db, outbox) => SubmitAsync(db, outbox, email, ct), ct);

            using IServiceScope reader = host.Services.CreateScope();
            using IDisposable binding = (await VerifyAsync(reader, ct))();
            InquiriesDbContext committed = reader.ServiceProvider.GetRequiredService<InquiriesDbContext>();
            InquiryId id = await committed.Inquiries.Where(row => row.Email == email).Select(row => row.Id).SingleAsync(ct);

            await InterruptAsync(host, (db, outbox) => AddInquiryCommentHandler.HandleAsync(
                new(id, Guid.NewGuid().ToString(), "Staff", "Reply", false), db, outbox, TimeProvider.System, ct), ct);
            await InterruptAsync(host, (db, outbox) => UpdateInquiryStatusHandler.HandleAsync(
                new(id.Value, InquiryStatus.Reviewed), db, outbox, TimeProvider.System, ct), ct);
            (await committed.Inquiries.SingleAsync(row => row.Id == id, ct)).Status.Should().Be(InquiryStatus.Reviewed);
            (await committed.InquiryComments.CountAsync(row => row.InquiryId == id, ct)).Should().Be(1);

            stored = [.. (await runtime.Storage.Admin.AllIncomingAsync()).Where(item => !prior.Contains(item.Id))];
            stored.Should().HaveCount(8);
            stored.Count(item => item.MessageType == typeof(InquirySubmittedEvent).FullName).Should().Be(3);
            stored.Count(item => item.MessageType == typeof(InquiryCommentAddedEvent).FullName).Should().Be(3);
            stored.Count(item => item.MessageType == typeof(InquiryStatusChangedEvent).FullName).Should().Be(2);
            stored.Select(item => item.Destination).Should().OnlyHaveUniqueItems();
            stored.Should().OnlyContain(item => item.TenantId == Owner
                && item.Headers[TenantDelivery.TenantHeader] == Owner
                && item.Headers[TenantDelivery.ProductHeader] == Product);
        }

        IEmailService mail = Substitute.For<IEmailService>();
        ISseDispatcher realtime = Substitute.For<ISseDispatcher>();
        await using WebApplicationFactory<Program> replacement = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton(mail);
                services.AddSingleton(realtime);
            }));
        IWolverineRuntime worker = replacement.Services.GetRequiredService<IWolverineRuntime>();
        HashSet<Guid> pending = stored.Select(item => item.Id).ToHashSet();
        Envelope[] recovered = [.. (await worker.Storage.Admin.AllIncomingAsync()).Where(item => pending.Contains(item.Id))];
        await worker.EnqueueDirectlyAsync(recovered);

        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        foreach (Envelope envelope in stored)
        {
            while (!await worker.Storage.Inbox.IsHandledAsync(envelope, deadline.Token))
            {
                await Task.Delay(100, deadline.Token);
            }
        }

        using IServiceScope receipts = replacement.Services.CreateScope();
        using IDisposable owner = (await VerifyAsync(receipts, ct))();
        NotificationsDbContext notifications = receipts.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        (await notifications.Notifications.CountAsync(row => row.UserId == TestConstants.AdminUserId
            && row.Message.Contains(email), ct)).Should().Be(1);
        await mail.Received(2).SendAsync(email, Arg.Any<string?>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await mail.Received(1).SendAsync("admin@example.com", Arg.Any<string?>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await realtime.Received(3).SendToTenantAsync(TestConstants.TestTenantId, Arg.Any<RealtimeEnvelope>(), Arg.Any<CancellationToken>());
    }

    private static Task SubmitAsync(InquiriesDbContext db, IDbContextOutbox outbox, string email, CancellationToken ct)
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Inquiries:AdminUserIds:0"] = TestConstants.AdminUserId.ToString(),
            ["Inquiries:AdminEmail"] = "admin@example.com"
        }).Build();

        return SubmitInquiryHandler.HandleAsync(
            new("Recovery", email, "555-0100", null, TestConstants.AdminUserId.ToString(), "Web", "Flexible", "June", "Test"),
            db, outbox, configuration, TimeProvider.System, ct);
    }

    private static async Task InterruptAsync(WebApplicationFactory<Program> host,
        Func<InquiriesDbContext, IDbContextOutbox, Task> write, CancellationToken ct)
    {
        using IServiceScope producer = host.Services.CreateScope();
        using IDisposable binding = (await VerifyAsync(producer, ct))();
        InquiriesDbContext db = producer.ServiceProvider.GetRequiredService<InquiriesDbContext>();
        IDbContextOutbox interrupted = Outbox(producer, producer.ServiceProvider.GetRequiredService<IWolverineRuntime>());
        interrupted.Configure().FlushOutgoingMessagesAsync()
            .Returns(Task.FromException(new IOException("Dispatch interrupted")));
        Func<Task> submit = () => write(db, interrupted);
        IOException failure = (await submit.Should().ThrowAsync<IOException>().WithMessage("Dispatch interrupted")).Which;
        failure.Should().BeAssignableTo<ITerminalFailure>("recovery must not rerun the command");
    }

    private static IDbContextOutbox Outbox(IServiceScope producer, IWolverineRuntime runtime) =>
        Substitute.ForTypeForwardingTo<IDbContextOutbox, DbContextOutbox>(
            runtime, producer.ServiceProvider.GetServices<IDomainEventScraper>());

    private static ValueTask<Func<IDisposable>> VerifyAsync(IServiceScope scope, CancellationToken ct) =>
        scope.ServiceProvider.GetRequiredService<IWorkerTenantScope>().BindAsync(
            TestConstants.TestTenantId, TestConstants.TestProductId, ct);
}
