using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Wallow.Notifications.Application.Channels.Sms.Delivery;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Notifications.Domain.Channels.Sms.ValueObjects;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Infrastructure.Persistence.Configurations;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Delivery;

internal sealed record WelcomePayload(DateTime OccurredAt, Guid UserId, string Phone, string Body, Guid ConsentId, Guid Generation);

internal sealed class WelcomeSmsPolicy(NotificationsDbContext db,
    IEnumerable<IWelcomeSmsVerifier> verifiers, IDataProtectionProvider protection, AppriseSmsAdapter adapter,
    IOptionsMonitor<ManagedSmsOptions> options, IConfiguration configuration, TimeProvider clock)
{
    private IDataProtector Protector(Guid eventId) =>
        protection.CreateProtector("Wallow.WelcomeSms.v1", db.CurrentTenantId.Value.ToString("N"), eventId.ToString("N"));

    internal WelcomePayload Unprotect(WelcomeSms message) =>
        JsonSerializer.Deserialize<WelcomePayload>(Protector(message.EventId).Unprotect(message.ProtectedPayload ?? throw new JsonException())) ?? throw new JsonException();

    private async Task<(Guid ConsentId, Guid Generation)?> EvidenceAsync(Guid eventId, DateTime occurredAt, Guid user, string phone, CancellationToken ct)
    {
        IWelcomeSmsVerifier[] sources = verifiers.Take(2).ToArray();
        if (sources.Length != 1 ||
            await sources[0].VerifyAsync(db.CurrentTenantId, eventId, occurredAt, user, phone, ct) is not { } id || id == Guid.Empty)
        {
            return null;
        }

        // A slow external verification must not mask a local opt-out. Check the
        // matching grant and both vetoes in one tenant-filtered statement last.
        SmsPreference? consent = await db.SmsPreferences.SingleOrDefaultAsync(p =>
            p.UserId == user && p.IsOptedIn && p.PhoneNumber.Value == phone &&
            !db.ChannelPreferences.Any(c => c.UserId == user && c.ChannelType == ChannelType.Sms &&
                (c.NotificationType == "*" || c.NotificationType == "Welcome") && !c.IsEnabled), ct);
        return consent is null ? null : (consent.Id.Value, id);
    }

    internal async Task<bool> StillEligibleAsync(WelcomeSms message, WelcomePayload payload, CancellationToken ct) =>
        message.TenantId == db.CurrentTenantId &&
        await EvidenceAsync(message.EventId, payload.OccurredAt, payload.UserId, payload.Phone, ct) == (payload.ConsentId, payload.Generation);

    internal async Task<WelcomeSms> PrepareAsync(UserRegisteredEvent registration, CancellationToken ct)
    {
        TenantId tenant = db.CurrentTenantId;
        Guid id = registration.EventId;
        DateTimeOffset now = clock.GetUtcNow();
        DateTimeOffset expires = new DateTimeOffset(registration.OccurredAt).AddHours(24);
        WelcomeSms Suppress(string reason) => WelcomeSms.Record(tenant, id, expires, DeliveryStatus.Suppressed, reason);

        if (!options.CurrentValue.EnqueueEnabled)
        {
            return Suppress("sms-disabled");
        }
        if (now >= expires)
        {
            return Suppress("expired");
        }
        string? phone = registration.PhoneNumber;
        if (string.IsNullOrWhiteSpace(phone))
        {
            return Suppress("no-phone");
        }
        if (!AppriseSmsAdapter.IsNumber(phone))
        {
            return WelcomeSms.Record(tenant, id, expires, DeliveryStatus.Failed, "invalid-phone");
        }
        (Guid ConsentId, Guid Generation)? proof;
        try
        {
            proof = await EvidenceAsync(id, registration.OccurredAt, registration.UserId, phone, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Verification errors can contain a phone number or provider text.
            return WelcomeSms.Record(tenant, id, expires, DeliveryStatus.Blocked, "verification-unavailable");
        }
        if (proof is not { } evidence)
        {
            return Suppress("consent-unavailable");
        }
        SmsRoute? route = adapter.Resolve(tenant);
        if (route is null)
        {
            return WelcomeSms.Record(tenant, id, expires, DeliveryStatus.Blocked, "route-invalid");
        }
        if (!route.Enabled)
        {
            return Suppress("route-disabled");
        }

        // Do not include user-controlled names or links in a paid welcome message.
        string body = $"Welcome to {configuration["Branding:AppName"] ?? "Wallow"}! Your account is ready.";
        int segments = SmsContent.Segments(body);
        if (phone == route.From || segments == 0)
        {
            return WelcomeSms.Record(tenant, id, expires, DeliveryStatus.Failed, "invalid-sms");
        }
        if (segments > route.MaxSegments || segments > route.DailySegmentLimit)
        {
            return Suppress("segment-limit");
        }

        WelcomePayload payload = new(registration.OccurredAt, registration.UserId, phone, body, evidence.ConsentId, evidence.Generation);
        return WelcomeSms.Queue(tenant, id, expires, now, Protector(id).Protect(JsonSerializer.Serialize(payload)),
            route.Fingerprint(), segments);
    }
}

public sealed partial class WelcomeSmsQueue(IServiceScopeFactory scopes, ITenantContext context,
    TimeProvider clock, ILogger<WelcomeSmsQueue> logger) : IWelcomeSmsQueue
{
    public async Task ReceiveAsync(UserRegisteredEvent registration, Guid? envelopeTenant, CancellationToken cancellationToken)
    {
        // Platform registrations are deliberately ineligible. Never infer a tenant from the event.
        if (registration.TenantId is not { } tenantId || tenantId == Guid.Empty || tenantId == TenantId.Platform.Value)
        {
            LogIneligible(logger, registration.EventId);
            return;
        }
        DateTimeOffset now = clock.GetUtcNow();
        if (envelopeTenant != tenantId || !context.IsResolved || context.TenantId.Value != tenantId || registration.EventId == Guid.Empty ||
            registration.UserId == Guid.Empty || registration.OccurredAt.Kind != DateTimeKind.Utc ||
            registration.OccurredAt < now.UtcDateTime.AddDays(-30) || registration.OccurredAt > now.UtcDateTime.AddMinutes(5))
        {
            LogBlocked(logger, registration.EventId);
            return;
        }

        // Resolve EF and policy dependencies only after Wolverine restored the trusted envelope tenant.
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(context.TenantId);
        NotificationsDbContext db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        if (await db.WelcomeSms.AnyAsync(m => m.EventId == registration.EventId, cancellationToken))
        {
            return;
        }

        WelcomeSmsPolicy policy = scope.ServiceProvider.GetRequiredService<WelcomeSmsPolicy>();
        WelcomeSms message = await policy.PrepareAsync(registration, cancellationToken);
        db.WelcomeSms.Add(message);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (message.Status == DeliveryStatus.Blocked)
            {
                LogBlocked(logger, registration.EventId);
            }
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: WelcomeSmsConfiguration.Key })
        {
            // The original receipt wins, including suppression with no recipient.
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Welcome SMS suppressed outside tenant scope for event {EventId}")]
    private static partial void LogIneligible(ILogger logger, Guid eventId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Welcome SMS blocked by source or route policy for event {EventId}")]
    private static partial void LogBlocked(ILogger logger, Guid eventId);
}
