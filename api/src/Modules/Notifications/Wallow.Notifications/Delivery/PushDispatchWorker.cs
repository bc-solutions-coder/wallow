using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Delivery;

internal sealed partial class PushDispatchWorker(
    IServiceScopeFactory scopes, IOptionsMonitor<ManagedPushOptions> options,
    TimeProvider clock, ILogger<PushDispatchWorker> logger) : BackgroundService
{
    private readonly TenantRotation _rotation = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(5), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogScanFailed(logger);
            }
        }
    }

    internal async Task RunOnceAsync(CancellationToken ct)
    {
        if (!options.CurrentValue.DispatchEnabled)
        {
            return;
        }

        TenantId[] tenants;
        await using (AsyncServiceScope scan = scopes.CreateAsyncScope())
        {
            NotificationsDbContext db = scan.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            DateTimeOffset now = clock.GetUtcNow();
            // Only due tenant IDs cross the filter. Resolve a fresh context for each tenant.
            tenants = await _rotation.NextAsync(db.PushDeliveries.IgnoreQueryFilters()
                .Where(m => m.DueAt <= now && m.TenantId != default && m.TenantId != TenantId.Platform)
                .GroupBy(m => m.TenantId).OrderBy(g => g.Min(m => m.DueAt))
                .ThenBy(g => g.Key).Select(g => g.Key), ct);
        }

        foreach (TenantId tenant in tenants)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using AsyncServiceScope scope = scopes.CreateAsyncScope();
                using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(tenant);
                await scope.ServiceProvider.GetRequiredService<PushDispatcher>().DispatchAsync(tenant, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                LogTenantFailed(logger, tenant.Value);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Managed push scan failed")]
    private static partial void LogScanFailed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Managed push dispatch failed for tenant {TenantId}")]
    private static partial void LogTenantFailed(ILogger logger, Guid tenantId);
}

internal sealed partial class PushDispatcher(NotificationsDbContext db, IOptionsMonitor<ManagedPushOptions> options,
    PushPolicy policy, ApprisePushAdapter adapter, IHttpClientFactory clients, IDeviceRegistrationRepository devices,
    TimeProvider clock, ILogger<PushDispatcher> logger)
{
    internal async Task DispatchAsync(TenantId tenant, CancellationToken ct)
    {
        if (db.CurrentTenantId != tenant || tenant == default || tenant == TenantId.Platform)
        {
            throw new InvalidOperationException("Incorrect push dispatch scope.");
        }
        for (int i = 0; i < 4 && options.CurrentValue.DispatchEnabled; i++)
        {
            DateTimeOffset now = clock.GetUtcNow();
            PushDelivery? delivery = await db.PushDeliveries.AsTracking().Where(d => d.DueAt <= now)
                .OrderBy(d => d.DueAt).ThenBy(d => d.SourceId).ThenBy(d => d.RegistrationId).FirstOrDefaultAsync(ct);
            if (delivery is null)
            {
                return;
            }
            try
            {
                delivery.Apply(delivery.Progress.Claim(now));
                if (delivery.Status == DeliveryStatus.Claimed)
                {
                    await db.SaveChangesAsync(ct);
                    await SendClaimedAsync(delivery, ct);
                }
                await PersistAsync(delivery, ct);
                if (delivery.Status is DeliveryStatus.Unknown or DeliveryStatus.Blocked)
                {
                    LogNeedsAttention(logger, delivery.SourceId, delivery.Status);
                }
            }
            catch (DbUpdateConcurrencyException)
            {
                // A different worker owns this lease. Never replay HTTP on a persistence conflict.
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task PersistAsync(PushDelivery delivery, CancellationToken ct)
    {
        if (delivery.DueAt is not null)
        {
            await db.SaveChangesAsync(ct);
            return;
        }

        // Read the parent version BEFORE sibling statuses. Concurrent completions serialize
        // on that version in the same database transaction as the terminal device write.
        PushOperation operation = await db.PushOperations.AsTracking().SingleAsync(o => o.SourceId == delivery.SourceId, ct);
        while (true)
        {
            List<DeliveryStatus> statuses = await db.PushDeliveries.Where(d =>
                    d.SourceId == delivery.SourceId && d.RegistrationId != delivery.RegistrationId)
                .Select(d => d.Status).ToListAsync(ct);
            statuses.Add(delivery.Status);
            operation.Aggregate(statuses);
            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateConcurrencyException ex) when (ex.Entries.Count == 1 && ex.Entries[0].Entity == operation)
            {
                await db.Entry(operation).ReloadAsync(ct);
            }
        }
    }

    private async Task SendClaimedAsync(PushDelivery delivery, CancellationToken ct)
    {
        PushOperation operation = await db.PushOperations.SingleAsync(o => o.SourceId == delivery.SourceId, ct);
        PushPayload payload;
        try
        {
            payload = policy.Unprotect(operation);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            delivery.Apply(delivery.Progress.Complete(DeliveryStatus.Blocked, clock.GetUtcNow(), "payload-unavailable"));
            return;
        }

        if (await CheckAsync(operation, delivery, ct) is null || delivery.DueAt <= clock.GetUtcNow())
        {
            return;
        }
        delivery.Apply(delivery.Progress.BeginAttempt(clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);

        // The reservation is durable. Re-read policy, route and owner after this last write.
        if (await CheckAsync(operation, delivery, ct) is not { } resolved ||
            !await db.PushDeliveries.AnyAsync(d => d.SourceId == delivery.SourceId && d.RegistrationId == delivery.RegistrationId &&
                d.Version == delivery.Version && d.Status == DeliveryStatus.Dispatching, ct) ||
            delivery.DueAt <= clock.GetUtcNow())
        {
            return;
        }
        if (!options.CurrentValue.DispatchEnabled)
        {
            delivery.Apply(delivery.Progress.PauseBeforeSend(clock.GetUtcNow()));
            return;
        }

        PushMessage message = PushMessage.Create(operation.TenantId, operation.RecipientId, payload.Title, payload.Body, clock);
        message.SetClickPath(payload.ClickPath);
        TransportResult result = await NotificationMetrics.SubmitAsync("push", delivery.RouteRevision,
            () => SendAsync(resolved.Device, resolved.Target, message, ct));
        if (result.Reason == "subscription-expired" && await CheckAsync(operation, delivery, ct, recordDenial: false) is { } latest)
        {
            latest.Device.Deactivate();
            await devices.SaveDeactivationAsync(latest.Device, ct);
        }
        delivery.Apply(delivery.Progress.Complete(result.Status, clock.GetUtcNow(), result.Reason, result.RetryAfter,
            resolved.Target.Native is null ? TimeSpan.FromDays(1) : null));
    }

    private async Task<(DeviceRegistration Device, PushTarget Target)?> CheckAsync(
        PushOperation operation, PushDelivery delivery, CancellationToken ct, bool recordDenial = true)
    {
        void Deny(DeliveryStatus status, string reason)
        {
            if (recordDenial)
            {
                delivery.Apply(delivery.Progress.Complete(status, clock.GetUtcNow(), reason));
            }
        }

        if (operation.TenantId != db.CurrentTenantId || delivery.TenantId != operation.TenantId)
        {
            Deny(DeliveryStatus.Blocked, "scope-mismatch");
            return null;
        }
        if (!await policy.AllowsAsync(operation.RecipientId, operation.NotificationType, ct))
        {
            Deny(DeliveryStatus.Suppressed, "policy-denied");
            return null;
        }
        DeviceRegistration? device = await db.DeviceRegistrations.SingleOrDefaultAsync(d =>
            d.Id == delivery.RegistrationId && d.IsActive && d.UserId == operation.RecipientId &&
            d.Generation == delivery.Generation && d.Platform == delivery.Platform, ct);
        TenantPushConfiguration? config = await db.TenantPushConfigurations.SingleOrDefaultAsync(
            c => c.Platform == delivery.Platform, ct);
        DateTimeOffset now = clock.GetUtcNow();
        if (device is null || device.Subscription?.ExpirationTime <= now.ToUnixTimeMilliseconds() || delivery.ExpiresAt <= now)
        {
            Deny(DeliveryStatus.Suppressed, "expired-or-unregistered");
            return null;
        }
        if (delivery.RouteRevision is null)
        {
            Deny(DeliveryStatus.Blocked, "missing-route");
            return null;
        }
        PushResolution resolution = policy.Resolve(device, config, delivery.RouteRevision);
        if (resolution.Target is not { } target)
        {
            Deny(resolution.Status, resolution.Reason!);
            return null;
        }
        return (device, target);
    }

    private async Task<TransportResult> SendAsync(DeviceRegistration device, PushTarget target,
        PushMessage message, CancellationToken ct)
    {
        if (target.Native is { } route)
        {
            return await adapter.SendAsync(route, device, message, ct);
        }
        using HttpClient http = clients.CreateClient("Push_WebPush");
        WebPushPushProvider web = new(http, target.WebCredentials!, device);
        PushDeliveryResult result = await web.SendAsync(message, device.Token, ct);
        return result switch
        {
            { Success: true } => new(DeliveryStatus.Accepted),
            { Uncertain: true } => new(DeliveryStatus.Unknown, "unconfirmed-transport"),
            { SubscriptionExpired: true } => new(DeliveryStatus.Failed, "subscription-expired"),
            { Retryable: true } => new(DeliveryStatus.Pending, "web-push-transient", result.RetryAfter),
            _ => new(DeliveryStatus.Failed, "web-push-rejected")
        };
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Managed push {OperationId} needs attention ({Status})")]
    private static partial void LogNeedsAttention(ILogger logger, Guid operationId, DeliveryStatus status);
}
