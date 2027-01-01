using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Wallow.Identity.Domain.Entities;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Notifications.Domain.Preferences.Entities;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Inquiries;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;

namespace Wallow.Api.Tests.Integration.NotificationJourney;

[Trait("Category", "E2E")]
[Trait("Fixture", "NotificationJourney")]
public sealed partial class NotificationJourneyTests
{
    private const string RestartFile = "/fixture/restart.json";
    private sealed record Restart(Guid Tenant, Guid Other, Guid Inquiry, Guid Transition);

    public static bool IsFixture => Environment.GetEnvironmentVariable("WALLOW_NOTIFICATION_JOURNEY") == "1";

    [Fact(Skip = "Requires scripts/test-notification-journey.sh", SkipUnless = nameof(IsFixture))]
    public async Task StatusChange_ReachesOnlyTheSubmitterAndAuthorizedReaders()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        if (File.Exists(RestartFile))
        {
            Restart restart = JsonSerializer.Deserialize<Restart>(await File.ReadAllTextAsync(RestartFile, ct))!;
            await RecoverAsync(restart, ct);
            await File.WriteAllTextAsync("/fixture/verified", "ok", ct);
            return;
        }

        WallowUser account = WallowUser.Create("Other", "Address", $"account-{Guid.NewGuid():N}@example.org", TimeProvider.System);
        Organization owner = Organization.Create(default, "Owner", $"owner-{Guid.NewGuid():N}", account.Id, TimeProvider.System);
        Organization other = Organization.Create(default, "Other", $"other-{Guid.NewGuid():N}", account.Id, TimeProvider.System);
        TenantId tenant = owner.TenantId;
        await using JourneyHost host = new(tenant);
        host.UseKestrel(0);
        await host.SeedAsync(owner, other, account, ct);
        using IServiceScope scope = host.Services.CreateScope();
        using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(tenant);
        InquiriesDbContext db = scope.ServiceProvider.GetRequiredService<InquiriesDbContext>();
        NotificationsDbContext mail = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        using MailEvidence sink = new();
        using HttpClient writer = host.As(tenant, "inquiries.write");
        using StatusObservers streams = new(host, tenant, other.TenantId);
        await StatusWrites.RequireDurableConsumersAsync(db, ct);
        InquiryId id = await SeedInquiryAsync(db, null, ct);
        await streams.OpenAsync(ct);

        await PatchAsync(writer, id, "Reviewed", HttpStatusCode.OK, ct);
        (await db.Inquiries.SingleAsync(ct)).Status.Should().Be(InquiryStatus.Reviewed);
        InquiryTransition first = await db.StatusTransitions.SingleAsync(ct);
        first.TenantId.Should().Be(tenant);
        await ExpectDeliveryAsync(mail, first.Id, EmailStatus.Accepted, ct);
        await AssertTotalsAsync(db, mail, 1, ct);
        await sink.ExpectAsync(1, id.Value, "New", "Reviewed", ct);
        await streams.ExpectAsync(id.Value, "Reviewed", ct);

        await PatchAsync(writer, InquiryId.New(), "Reviewed", HttpStatusCode.NotFound, ct);
        await PatchAsync(streams.Reader, id, "Contacted", HttpStatusCode.Forbidden, ct);
        await PatchAsync(streams.Foreign, id, "Contacted", HttpStatusCode.NotFound, ct);
        await PatchAsync(writer, id, "Bogus", HttpStatusCode.BadRequest, ct);
        await PatchAsync(writer, id, "Reviewed", HttpStatusCode.UnprocessableEntity, ct);
        await PatchAsync(writer, id, "Closed", HttpStatusCode.UnprocessableEntity, ct);
        await StatusWrites.RollBackAtCommitAsync(db, writer, id, ct);
        await AssertTotalsAsync(db, mail, 1, ct);
        await sink.CountAsync(1, ct);
        await streams.VerifyIsolationAsync(ct);

        await StatusWrites.RetryAtCommitAsync(db, writer, id, ct);
        InquiryTransition second = await db.StatusTransitions.SingleAsync(t => t.NewStatus == "Contacted", ct);
        second.Id.Should().NotBe(first.Id);
        await ExpectDeliveryAsync(mail, second.Id, EmailStatus.Accepted, ct);
        await sink.ExpectAsync(2, id.Value, "Reviewed", "Contacted", ct);
        await streams.ExpectAsync(id.Value, "Contacted", ct);

        InquiryId race = await SeedInquiryAsync(db, account.Id, ct);
        await StatusWrites.CompeteAsync(db, writer, race, ct);
        InquiryTransition winner = await db.StatusTransitions.SingleAsync(t => t.InquiryId == race, ct);
        Guid.Parse(winner.SubmitterId!).Should().Be(account.Id);
        await ExpectDeliveryAsync(mail, winner.Id, EmailStatus.Accepted, ct);
        await sink.ExpectAsync(3, race.Value, "New", "Reviewed", ct);
        await streams.ExpectAsync(race.Value, "Reviewed", ct);

        // Both wildcard and type-specific preferences veto the submitted address.
        Guid another = Guid.NewGuid();
        mail.AddRange(ChannelPreference.Create(account.Id, ChannelType.Email, "*", TimeProvider.System, false),
            ChannelPreference.Create(another, ChannelType.Email, "InquiryStatusChanged", TimeProvider.System, false));
        await mail.SaveChangesAsync(ct);
        foreach (Guid user in new[] { account.Id, another })
        {
            InquiryId linked = await SeedInquiryAsync(db, user, ct);
            await PatchAsync(writer, linked, "Reviewed", HttpStatusCode.OK, ct);
            InquiryTransition denied = await db.StatusTransitions.SingleAsync(t => t.InquiryId == linked, ct);
            await ExpectDeliveryAsync(mail, denied.Id, EmailStatus.Suppressed, ct);
            await streams.ExpectAsync(linked.Value, "Reviewed", ct);
        }

        ManagedEmailOptions settings = host.Services.GetRequiredService<IOptionsMonitor<ManagedEmailOptions>>().CurrentValue;
        settings.DispatchEnabled = false;
        InquiryId guest = await SeedInquiryAsync(db, null, ct);
        await PatchAsync(writer, guest, "Reviewed", HttpStatusCode.OK, ct);
        InquiryTransition queued = await db.StatusTransitions.SingleAsync(t => t.InquiryId == guest, ct);
        await ExpectDeliveryAsync(mail, queued.Id, EmailStatus.Pending, ct);
        Inquiry late = await db.Inquiries.AsTracking().SingleAsync(i => i.Id == guest, ct);
        late.LinkToSubmitter(account.Id.ToString(), TimeProvider.System);
        await db.SaveChangesAsync(ct);
        await streams.ExpectAsync(guest.Value, "Reviewed", ct);
        settings.DispatchEnabled = true;
        await ExpectDeliveryAsync(mail, queued.Id, EmailStatus.Suppressed, ct);
        await AssertTotalsAsync(db, mail, 6, ct);
        await sink.CountAsync(3, ct);

        // Leave a committed, expired pre-send claim behind for the next process.
        settings.DispatchEnabled = false;
        InquiryId interrupted = await SeedInquiryAsync(db, null, ct);
        await PatchAsync(writer, interrupted, "Reviewed", HttpStatusCode.OK, ct);
        InquiryTransition pending = await db.StatusTransitions.SingleAsync(t => t.InquiryId == interrupted, ct);
        await ExpectDeliveryAsync(mail, pending.Id, EmailStatus.Pending, ct);
        EmailMessage work = await mail.EmailMessages.AsTracking().SingleAsync(m => m.Status == EmailStatus.Pending, ct);
        work.Claim(DateTimeOffset.UtcNow);
        await mail.SaveChangesAsync(ct);
        await mail.EmailMessages.Where(m => m.Id == work.Id).ExecuteUpdateAsync(
            setters => setters.SetProperty(m => m.DueAt, DateTimeOffset.UtcNow.AddMinutes(-1)), ct);
        await streams.ExpectAsync(interrupted.Value, "Reviewed", ct);
        await sink.CountAsync(3, ct);
        await File.WriteAllTextAsync(RestartFile, JsonSerializer.Serialize(
            new Restart(tenant.Value, other.TenantId.Value, interrupted.Value, pending.Id)), ct);
    }

    private static async Task RecoverAsync(Restart restart, CancellationToken ct)
    {
        TenantId tenant = TenantId.Create(restart.Tenant);
        await using JourneyHost host = new(tenant);
        host.UseKestrel(0);
        using IServiceScope scope = host.Services.CreateScope();
        IServiceProvider services = scope.ServiceProvider;
        using MailEvidence sink = new();
        using HttpClient writer = host.As(tenant, "inquiries.write");
        using StatusObservers streams = new(host, tenant, TenantId.Create(restart.Other));
        await streams.OpenAsync(ct);
        InquiriesDbContext db = services.GetRequiredService<InquiriesDbContext>();
        NotificationsDbContext mail = services.GetRequiredService<NotificationsDbContext>();
        db.SetTenant(tenant);
        mail.SetTenant(tenant);
        await ExpectDeliveryAsync(mail, restart.Transition, EmailStatus.Accepted, ct);
        await sink.ExpectAsync(4, restart.Inquiry, "New", "Reviewed", ct);
        await ReplayAsync(services, restart.Tenant, restart.Transition, ct);
        await streams.ExpectAsync(restart.Inquiry, "Reviewed", ct);
        await AssertTotalsAsync(db, mail, 7, ct);

        await VerifySubmissionAndRepliesAsync(host, tenant, db, mail, writer, streams, sink, ct);
        await VerifyGuestReplyAsync(db, mail, writer, streams, sink, ct);

        InquiryId ambiguous = await SeedInquiryAsync(db, null, ct);
        await File.WriteAllTextAsync("/fixture/drop", "once", ct);
        await PatchAsync(writer, ambiguous, "Reviewed", HttpStatusCode.OK, ct);
        InquiryTransition lost = await db.StatusTransitions.SingleAsync(t => t.InquiryId == ambiguous, ct);
        await ExpectDeliveryAsync(mail, lost.Id, EmailStatus.Unknown, ct);
        await sink.ExpectAsync(8, ambiguous.Value, "New", "Reviewed", ct, "dropped");
        await streams.ExpectAsync(ambiguous.Value, "Reviewed", ct);
        await ReplayAsync(services, restart.Tenant, lost.Id, ct);
        await streams.ExpectAsync(ambiguous.Value, "Reviewed", ct);

        await File.WriteAllTextAsync("/fixture/stop", "stop", ct);
        await UntilAsync(() => Task.FromResult(File.Exists("/fixture/stopped")), "Apprise did not stop", ct);
        InquiryId outage = await SeedInquiryAsync(db, null, ct);
        await PatchAsync(writer, outage, "Reviewed", HttpStatusCode.OK, ct);
        InquiryTransition offline = await db.StatusTransitions.SingleAsync(t => t.InquiryId == outage, ct);
        await ExpectDeliveryAsync(mail, offline.Id, EmailStatus.Unknown, ct);
        await streams.ExpectAsync(outage.Value, "Reviewed", ct);
        await ExpectDeliveryAsync(mail, lost.Id, EmailStatus.Unknown, ct);
        await AssertTotalsAsync(db, mail, 9, ct, additional: 3);
        await sink.VerifyOutageAsync(outage.Value, ct);

        // An intentional route shutdown freezes a zero-send decision, even if
        // the original event is replayed once the route is back on.
        ManagedEmailOptions options = host.Services.GetRequiredService<IOptionsMonitor<ManagedEmailOptions>>().CurrentValue;
        EmailRoute route = options.Routes.Single(r => r.Purpose == "InquiryStatusChanged" && r.NotificationType == null);
        route.Enabled = false;
        InquiryId disabled = await SeedInquiryAsync(db, null, ct);
        await PatchAsync(writer, disabled, "Reviewed", HttpStatusCode.OK, ct);
        InquiryTransition skipped = await db.StatusTransitions.SingleAsync(t => t.InquiryId == disabled, ct);
        await ExpectDeliveryAsync(mail, skipped.Id, EmailStatus.Suppressed, ct);
        await streams.ExpectAsync(disabled.Value, "Reviewed", ct);
        route.Enabled = true;
        await ReplayAsync(services, restart.Tenant, skipped.Id, ct);
        await streams.ExpectAsync(disabled.Value, "Reviewed", ct);
        await ExpectDeliveryAsync(mail, skipped.Id, EmailStatus.Suppressed, ct);
        await AssertTotalsAsync(db, mail, 10, ct, additional: 3);

        // A rejection in the email consumer must leave the separate SSE consumer live.
        options.Routes.Clear();
        InquiryId blocked = await SeedInquiryAsync(db, null, ct);
        await PatchAsync(writer, blocked, "Reviewed", HttpStatusCode.OK, ct);
        await streams.ExpectAsync(blocked.Value, "Reviewed", ct);
        await UntilAsync(async () => await db.Database.SqlQueryRaw<long>("""
            SELECT count(*) AS "Value" FROM wolverine.wolverine_dead_letters
            WHERE message_type LIKE '%InquiryStatusChangedEvent'
              AND exception_message LIKE 'Message handling failed.%'
              AND position(convert_to('application/vnd.wallow.protected-json', 'UTF8') in body) > 0
              AND position(convert_to('@example.org', 'UTF8') in body) = 0
              AND expires IS NOT NULL
            """).SingleAsync(ct) == 1, "expected a quarantined email after route removal", ct);
        await streams.VerifyIsolationAsync(ct);
        (await mail.EmailOperations.IgnoreQueryFilters().CountAsync(ct)).Should().Be(13);
        await sink.VerifyOutageAsync(outage.Value, ct);
    }

    private static async Task ReplayAsync(IServiceProvider services, Guid tenant, Guid transition, CancellationToken ct)
    {
        InquiryStatusReceipt? receipt;
        using (services.GetRequiredService<ITenantContextFactory>().CreateScope(TenantId.Create(tenant)))
        {
            receipt = await services.GetRequiredService<IInquiryStatusReader>().FindAsync(tenant, transition, ct);
        }

        // Publish with only persisted message metadata, outside HTTP and the owning scope.
        await services.GetRequiredService<IMessageBus>().PublishAsync(receipt!.Transition,
            new DeliveryOptions().WithHeader("X-Tenant-Id", tenant.ToString()));
    }

    internal static async Task<InquiryId> SeedInquiryAsync(InquiriesDbContext db, Guid? user, CancellationToken ct, string address = "Guest+Case@example.org")
    {
        Inquiry inquiry = Inquiry.Create("Guest", address, "12345", null, user?.ToString().ToUpperInvariant(),
            "Demo", "TBD", "TBD", "Status test", "127.0.0.1", TimeProvider.System);
        db.Add(inquiry);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        return inquiry.Id;
    }

    internal static async Task AssertTotalsAsync(InquiriesDbContext db, NotificationsDbContext mail, int count, CancellationToken ct, int additional = 0)
    {
        (await db.StatusTransitions.IgnoreQueryFilters().CountAsync(ct)).Should().Be(count);
        (await mail.EmailOperations.IgnoreQueryFilters().CountAsync(ct)).Should().Be(count + additional);
        (await mail.EmailMessages.IgnoreQueryFilters().CountAsync(ct)).Should().Be(count + additional);
    }

    internal static async Task ExpectDeliveryAsync(NotificationsDbContext mail, Guid transition, EmailStatus status, CancellationToken ct, string purpose = "InquiryStatusChanged")
    {
        IQueryable<EmailOperation> receipt = mail.EmailOperations.Where(o => o.SourceId == transition);
        await UntilAsync(() => receipt.AnyAsync(ct), $"no email operation for {transition}", ct);
        EmailOperation operation = await receipt.SingleAsync(ct);
        operation.Purpose.Should().Be(purpose);
        IQueryable<EmailMessage> messages = mail.EmailMessages.Where(m => m.OperationId == operation.Id);
        await UntilAsync(() => messages.AnyAsync(m => m.Status == status, ct), $"no {status} for {transition}", ct);
        EmailMessage message = await messages.SingleAsync(ct);
        message.RetryCount.Should().Be(status is EmailStatus.Pending or EmailStatus.Suppressed ? 0 : 1);
        if (status != EmailStatus.Pending)
        {
            message.DueAt.Should().BeNull();
        }
    }

    internal static async Task PatchAsync(HttpClient client, InquiryId id, string newStatus, HttpStatusCode expected, CancellationToken ct)
    {
        using HttpResponseMessage response = await client.PatchAsJsonAsync($"/v1/inquiries/{id.Value}/status", new { newStatus }, ct);
        response.StatusCode.Should().Be(expected, await response.Content.ReadAsStringAsync(ct));
    }

    internal static async Task UntilAsync(Func<Task<bool>> predicate, string reason, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(45);
        while (!await predicate())
        {
            Assert.True(DateTime.UtcNow < deadline, reason);
            await Task.Delay(150, ct);
        }
    }
}
