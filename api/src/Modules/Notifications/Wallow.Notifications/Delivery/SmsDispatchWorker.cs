using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Notifications.Domain.Channels.Sms.ValueObjects;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Infrastructure.Persistence.Configurations;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Delivery;

internal sealed partial class SmsDispatchWorker(
    IServiceScopeFactory scopes, IOptionsMonitor<ManagedSmsOptions> options,
    TimeProvider clock, ILogger<SmsDispatchWorker> logger) : BackgroundService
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
            tenants = await _rotation.NextAsync(db.WelcomeSms.IgnoreQueryFilters()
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
                await scope.ServiceProvider.GetRequiredService<SmsDispatcher>().DispatchAsync(tenant, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                LogTenantFailed(logger, tenant.Value);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Managed SMS scan failed")]
    private static partial void LogScanFailed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Managed SMS dispatch failed for tenant {TenantId}")]
    private static partial void LogTenantFailed(ILogger logger, Guid tenantId);
}

internal sealed partial class SmsDispatcher(
    NotificationsDbContext db, IOptionsMonitor<ManagedSmsOptions> options, WelcomeSmsPolicy policy,
    AppriseSmsAdapter adapter, TimeProvider clock, ILogger<SmsDispatcher> logger)
{
    internal async Task DispatchAsync(TenantId tenant, CancellationToken ct)
    {
        if (db.CurrentTenantId != tenant || tenant == default || tenant == TenantId.Platform)
        {
            throw new InvalidOperationException("Incorrect SMS dispatch scope.");
        }

        for (int i = 0; i < 4 && options.CurrentValue.DispatchEnabled; i++)
        {
            DateTimeOffset now = clock.GetUtcNow();
            WelcomeSms? message = await db.WelcomeSms.AsTracking().Where(m => m.DueAt <= now)
                .OrderBy(m => m.DueAt).ThenBy(m => m.EventId).FirstOrDefaultAsync(ct);
            if (message is null)
            {
                break;
            }
            try
            {
                message.Apply(message.Progress.Claim(now));
                await db.SaveChangesAsync(ct);
                if (message.Status == DeliveryStatus.Claimed)
                {
                    await SendClaimedAsync(message, ct);
                }
                if (message.Status is DeliveryStatus.Blocked or DeliveryStatus.Unknown)
                {
                    LogNeedsAttention(logger, message.EventId, message.Status);
                }
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another worker owns the lease or won a budget reservation. Only expired claims are retried.
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: SmsBudgetConfiguration.Key })
            {
                // Concurrent creation of today's tenant budget rolled back this attempt before any POST.
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task SendClaimedAsync(WelcomeSms message, CancellationToken ct)
    {
        if (message.ExpiresAt <= clock.GetUtcNow())
        {
            message.Apply(message.Progress.Complete(DeliveryStatus.Suppressed, clock.GetUtcNow(), "expired"));
            await db.SaveChangesAsync(ct);
            return;
        }

        WelcomePayload payload;
        try
        {
            payload = policy.Unprotect(message);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            message.Apply(message.Progress.Complete(DeliveryStatus.Blocked, clock.GetUtcNow(), "payload-unavailable"));
            await db.SaveChangesAsync(ct);
            return;
        }

        SmsRoute? route = await CheckAsync(message, payload, ct);
        if (route is null)
        {
            await db.SaveChangesAsync(ct);
            return;
        }

        DateOnly day = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        SmsBudget? budget = await db.SmsBudgets.AsTracking().SingleOrDefaultAsync(b => b.Day == day, ct);
        DateTimeOffset now = clock.GetUtcNow();
        if (message.DueAt <= now || !options.CurrentValue.DispatchEnabled)
        {
            return;
        }
        if (budget is null)
        {
            budget = new(message.TenantId, day);
            db.SmsBudgets.Add(budget);
        }
        if (!budget.TryReserve(message.Segments, route.DailySegmentLimit))
        {
            message.Apply(message.Progress.Complete(DeliveryStatus.Suppressed, now, "daily-segment-limit"));
            await db.SaveChangesAsync(ct);
            return;
        }

        // Commit the cost reservation and dispatch token atomically. Never refund uncertain work.
        message.Apply(message.Progress.BeginAttempt(now));
        await db.SaveChangesAsync(ct);
        if (!await db.WelcomeSms.AnyAsync(m => m.EventId == message.EventId && m.Version == message.Version &&
            m.Status == DeliveryStatus.Dispatching, ct))
        {
            return;
        }

        DateTimeOffset? deadline = message.DueAt;
        if (await CheckAsync(message, payload, ct) is not null)
        {
            now = clock.GetUtcNow();
            if (deadline <= now)
            {
                return;
            }
            if (!options.CurrentValue.DispatchEnabled || day != DateOnly.FromDateTime(now.UtcDateTime))
            {
                message.Apply(message.Progress.PauseBeforeSend(now));
            }
            else
            {
                TransportResult result = await NotificationMetrics.SubmitAsync("sms", message.RouteRevision,
                    () => adapter.SendAsync(message.TenantId, message.RouteRevision!, payload.Phone, payload.Body, ct));
                message.Apply(message.Progress.Complete(result.Status, clock.GetUtcNow(), result.Reason, result.RetryAfter));
                if (result.Status is DeliveryStatus.Accepted or DeliveryStatus.Unknown)
                {
                    await db.SaveChangesAsync(ct);
                    return;
                }
            }
        }

        // No POST or proven non-acceptance (including a trusted ingress throttle).
        // Release our reservation atomically with the policy or retry decision.
        while (true)
        {
            budget.Release(message.Segments);
            try
            {
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateConcurrencyException ex) when (ex.Entries.All(e => e.Entity is SmsBudget))
            {
                await db.Entry(budget).ReloadAsync(ct);
            }
        }
    }

    private async Task<SmsRoute?> CheckAsync(WelcomeSms message, WelcomePayload payload, CancellationToken ct)
    {
        bool eligible;
        try
        {
            eligible = await policy.StillEligibleAsync(message, payload, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            message.Apply(message.Progress.Complete(DeliveryStatus.Blocked, clock.GetUtcNow(), "verification-unavailable"));
            return null;
        }
        SmsRoute? route = adapter.Resolve(message.TenantId);
        DateTimeOffset now = clock.GetUtcNow();
        if (!eligible || message.ExpiresAt <= now)
        {
            message.Apply(message.Progress.Complete(DeliveryStatus.Suppressed, now, eligible ? "expired" : "consent-unavailable"));
        }
        else if (route is null || route.Fingerprint() != message.RouteRevision || SmsContent.Segments(payload.Body) != message.Segments)
        {
            message.Apply(message.Progress.Complete(DeliveryStatus.Blocked, now, "route-mismatch"));
        }
        else if (!route.Enabled)
        {
            message.Apply(message.Progress.Complete(DeliveryStatus.Suppressed, now, "route-disabled"));
        }
        else
        {
            return route;
        }
        return null;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Welcome SMS for event {EventId} requires reconciliation ({Status})")]
    private static partial void LogNeedsAttention(ILogger logger, Guid eventId, DeliveryStatus status);
}
