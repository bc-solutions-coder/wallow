using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Channels.Email.ValueObjects;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Channels.Push.Identity;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Notifications.Domain.Channels.Sms.ValueObjects;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Tests.Infrastructure.Delivery;

public sealed partial class ManagedEmailTests
{
    private Task SweepAsync(CancellationToken ct) =>
        _services.GetServices<IHostedService>().OfType<NotificationRetentionWorker>().Single().RunOnceAsync(ct);

    [Fact]
    public async Task SweepRedactsImportedDirectMessagesAndPreservesTheCutoverEvidence()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using NotificationsDbContext db = _services.GetRequiredService<IDbContextFactory<NotificationsDbContext>>().CreateDbContext();
        TenantId tenant = _request.TenantId;
        db.SetTenant(tenant);
        const string marker = "private-marker";
        EmailMessage mail = EmailMessage.Create(tenant, EmailAddress.Create("guest@example.org"),
            EmailAddress.Create("service@example.org"), EmailContent.Create(marker, marker), _clock);
        mail.MarkAsFailed(marker, _clock);
        SmsMessage sms = SmsMessage.Create(tenant, PhoneNumber.Create("+15551234567"), PhoneNumber.Create("+15551234568"),
            marker, _clock);
        sms.MarkAsFailed("restore-quarantine", _clock);
        PushMessage push = PushMessage.Create(tenant, UserId.New(), marker, marker, _clock);
        push.SetClickPath("/private-marker");
        db.AddRange(mail, sms, push);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        _clock.Now = _clock.Now.AddDays(1);
        await SweepAsync(ct);
        await SweepAsync(ct);
        EmailMessage storedMail = await db.EmailMessages.SingleAsync(ct);
        storedMail.Status.Should().Be(EmailStatus.Failed);
        storedMail.To.Should().BeNull();
        storedMail.From.Should().BeNull();
        storedMail.Content.Body.Should().NotContain(marker);
        storedMail.FailureReason.Should().NotContain(marker);
        SmsMessage storedSms = await db.SmsMessages.SingleAsync(ct);
        storedSms.To.Value.Should().Be("[redacted]");
        storedSms.From.Should().BeNull();
        storedSms.Body.Should().NotContain(marker);
        storedSms.FailureReason.Should().Be("restore-quarantine");
        PushMessage storedPush = await db.PushMessages.SingleAsync(ct);
        storedPush.Title.Should().NotContain(marker);
        storedPush.Body.Should().NotContain(marker);
        storedPush.ClickPath.Should().BeNull();
        _transport.Sent.Should().BeEmpty();
    }

    [Theory]
    [InlineData(23, EmailStatus.Accepted)]
    [InlineData(24, EmailStatus.Suppressed)]
    public async Task LegacyMailDrainsOnlyWithinItsContentLifetime(int hours, EmailStatus expected)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using NotificationsDbContext db = _services.GetRequiredService<IDbContextFactory<NotificationsDbContext>>().CreateDbContext();
        db.SetTenant(_request.TenantId);
        EmailOperation operation = new(_request.TenantId, _request.SourceId, _request.Purpose, _request.OccurredAt);
        const string key = "legacy-destination-key";
        IDataProtector protector = _services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("Wallow.ManagedEmail.v1", _request.TenantId.Value.ToString("N"), operation.Id.ToString("N"), key);
        string legacy = protector.Protect(JsonSerializer.Serialize(new
        {
            Destination = _request.Destinations[0],
            _request.Purpose,
            _request.SenderProfile,
            _request.Policy
        }));
        db.EmailOperations.Add(operation);
        db.EmailMessages.Add(EmailMessage.Queue(operation, key, legacy, _route.Fingerprint(),
            EmailContent.Create(_request.Subject, _request.Html), null, _clock.Now, null));
        await db.SaveChangesAsync(ct);

        _clock.Now = _clock.Now.AddHours(hours);
        EmailMessage message = await RunAsync();
        message.Status.Should().Be(expected);
        message.ProtectedRecipient.Should().BeNull();
        message.Content.Body.Should().NotContain(_request.Html);
        _transport.Sent.Should().HaveCount(expected == EmailStatus.Accepted ? 1 : 0);
    }

    [Fact]
    public async Task QueuedContentIsProtectedUntilSubmissionThenErased()
    {
        string marker = Guid.NewGuid().ToString("N");
        ManagedEmail request = _request with { Subject = marker, Html = $"<p>Private {marker}</p>" };
        _settings.DispatchEnabled = false;
        (await SubmitAsync(request)).Destinations.Should().Equal(EmailStatus.Pending);

        EmailMessage queued = await RunAsync();
        queued.Content.Subject.Should().NotContain(marker);
        queued.Content.Body.Should().NotContain(marker);
        queued.To.Should().BeNull();
        queued.ProtectedRecipient.Should().StartWith("v2.").And.NotContain("@").And.NotContain(marker);
        queued.ExpiresAt.Should().Be(_request.OccurredAt.AddDays(1));

        _settings.DispatchEnabled = true;
        EmailMessage completed = await RunAsync();
        completed.Status.Should().Be(EmailStatus.Accepted);
        completed.ProtectedRecipient.Should().BeNull();
        using JsonDocument requestBody = JsonDocument.Parse(_transport.Sent.Should().ContainSingle().Which);
        requestBody.RootElement.GetProperty("title").GetString().Should().Be(request.Subject);
        requestBody.RootElement.GetProperty("body").GetString().Should().Be(request.Html);
        (await SubmitAsync(request)).Status.Should().Be(SubmissionStatus.Duplicate);
    }

    [Theory]
    [InlineData(false, EmailStatus.Suppressed)]
    [InlineData(true, EmailStatus.Unknown)]
    public async Task PausedWorkerRespectsExpiryAndActiveLease(bool started, EmailStatus terminal)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        _settings.DispatchEnabled = false;
        ManagedEmail request = _request with { ExpiresAt = _clock.Now.AddSeconds(10) };
        await SubmitAsync(request);
        if (started)
        {
            await using NotificationsDbContext db = _services.GetRequiredService<IDbContextFactory<NotificationsDbContext>>().CreateDbContext();
            db.SetTenant(request.TenantId);
            EmailMessage queued = await db.EmailMessages.AsTracking().SingleAsync(ct);
            queued.Claim(_clock.Now);
            queued.BeginAttempt(_clock.Now);
            await db.SaveChangesAsync(ct);
        }

        _clock.Now = _clock.Now.AddSeconds(10);
        await SweepAsync(ct);
        if (started)
        {
            (await RunAsync()).ProtectedRecipient.Should().NotBeNull();
            _clock.Now = _clock.Now.AddMinutes(1);
            await SweepAsync(ct);
        }

        await SweepAsync(ct);
        _settings.DispatchEnabled = true;
        EmailMessage erased = await RunAsync();
        erased.Status.Should().Be(terminal);
        erased.DueAt.Should().BeNull();
        erased.ProtectedRecipient.Should().BeNull();
        (await SubmitAsync(request)).Status.Should().Be(SubmissionStatus.Duplicate);
        _transport.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task RetentionErasesExpiredPlatformSmsAndPushContentAcrossTenants()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using NotificationsDbContext db = _services.GetRequiredService<IDbContextFactory<NotificationsDbContext>>().CreateDbContext();
        DateTimeOffset now = _clock.Now;
        DateTimeOffset expires = now.AddMinutes(1);
        const string marker = "synthetic-marker";
        TenantId[] tenants = [TenantId.New(), TenantId.New()];
        db.PlatformEmails.Add(new PlatformEmail(Guid.NewGuid(), marker, "route", expires, now, true));
        foreach (TenantId tenant in tenants)
        {
            db.WelcomeSms.Add(WelcomeSms.Queue(tenant, Guid.NewGuid(), expires, now, marker, "route", 1));
            PushOperation operation = new()
            {
                TenantId = tenant,
                RecipientId = UserId.New(),
                SourceId = Guid.NewGuid(),
                NotificationType = "Alert",
                CreatedAt = now
            };
            operation.Queue(marker);
            db.PushOperations.Add(operation);
            foreach (PushPlatform platform in new[] { PushPlatform.Fcm, PushPlatform.Apns })
            {
                PushDelivery delivery = new()
                {
                    TenantId = tenant,
                    SourceId = operation.SourceId,
                    RegistrationId = DeviceRegistrationId.New(),
                    Platform = platform,
                    Generation = Guid.NewGuid(),
                    ExpiresAt = expires,
                    RouteRevision = "route"
                };
                delivery.Apply(new DeliveryProgress(DeliveryStatus.Pending, now, expires, 0, null, null));
                db.PushDeliveries.Add(delivery);
            }
        }
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        await SweepAsync(ct);
        (await db.PlatformEmails.SingleAsync(ct)).ProtectedDestination.Should().Be(marker);
        _clock.Now = expires;
        await SweepAsync(ct);
        (await db.PlatformEmails.SingleAsync(ct)).ProtectedDestination.Should().BeEmpty();
        foreach (TenantId tenant in tenants)
        {
            db.SetTenant(tenant);
            (await db.WelcomeSms.SingleAsync(ct)).ProtectedPayload.Should().BeNull();
            (await db.PushOperations.SingleAsync(ct)).ProtectedPayload.Should().BeNull();
            (await db.PushDeliveries.CountAsync(m => m.Status == DeliveryStatus.Suppressed, ct)).Should().Be(2);
        }
    }
}
