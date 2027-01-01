using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Delivery;

public sealed partial class EmailDispatchWorker(
    IServiceScopeFactory scopes, IOptionsMonitor<ManagedEmailOptions> options,
    TimeProvider clock, ILogger<EmailDispatchWorker> logger) : BackgroundService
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

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        if (!options.CurrentValue.DispatchEnabled)
        {
            return;
        }

        if (options.CurrentValue.IdentityEnabled)
        {
            try
            {
                await using AsyncServiceScope platform = scopes.CreateAsyncScope();
                await platform.ServiceProvider.GetRequiredService<PlatformEmailDelivery>().DispatchAsync(cancellationToken);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                LogScanFailed(logger);
            }
        }

        TenantId[] tenants;
        await using (AsyncServiceScope scan = scopes.CreateAsyncScope())
        {
            NotificationsDbContext db = scan.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            DateTimeOffset now = clock.GetUtcNow();
            // Only this projection crosses tenant boundaries. Never materialize a message here.
            tenants = await _rotation.NextAsync(db.EmailMessages.IgnoreQueryFilters()
                .Where(m => m.OperationId != null && m.DueAt <= now &&
                    m.TenantId != default && m.TenantId != TenantId.Platform)
                .GroupBy(m => m.TenantId).OrderBy(g => g.Min(m => m.DueAt))
                .ThenBy(g => g.Key).Select(g => g.Key), cancellationToken);
        }

        foreach (TenantId tenant in tenants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await using AsyncServiceScope scope = scopes.CreateAsyncScope();
                using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(tenant);
                await scope.ServiceProvider.GetRequiredService<EmailDispatcher>().DispatchAsync(tenant, cancellationToken);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                LogTenantFailed(logger, tenant.Value);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Managed email scan failed")]
    private static partial void LogScanFailed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Managed email dispatch failed for tenant {TenantId}")]
    private static partial void LogTenantFailed(ILogger logger, Guid tenantId);
}

public sealed partial class EmailDispatcher(
    NotificationsDbContext db, IOptionsMonitor<ManagedEmailOptions> options, EmailEligibility eligibility,
    EmailRoutes routes, AppriseEmailAdapter adapter, TimeProvider clock, ILogger<EmailDispatcher> logger,
    IdentityMailSource identity)
{
    internal async Task DispatchAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        if (db.CurrentTenantId != tenant || tenant == default || tenant == TenantId.Platform)
        {
            throw new InvalidOperationException("Incorrect dispatch scope.");
        }

        for (int i = 0; i < 4 && options.CurrentValue.DispatchEnabled; i++)
        {
            DateTimeOffset now = clock.GetUtcNow();
            EmailMessage? message = await db.EmailMessages.AsTracking()
                .Where(m => m.OperationId != null && m.DueAt <= now)
                .OrderBy(m => m.DueAt).ThenBy(m => m.DestinationKey).FirstOrDefaultAsync(cancellationToken);
            if (message is null)
            {
                break;
            }

            try
            {
                message.Claim(now);
                await db.SaveChangesAsync(cancellationToken);
                if (message.Status == EmailStatus.Claimed)
                {
                    await SendClaimedAsync(message, cancellationToken);
                }
                if (message.Status is EmailStatus.Blocked or EmailStatus.Unknown)
                {
                    LogNeedsAttention(logger, message.Id.Value, message.Status);
                }
            }
            catch (DbUpdateConcurrencyException)
            {
                // A competing claim or recovery replaced the token. Never repeat the HTTP request.
                LogLostLease(logger, message.Id.Value);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task SendClaimedAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        RecipientSnapshot snapshot;
        try
        {
            snapshot = eligibility.Unprotect(message);
        }
        catch (CryptographicException)
        {
            message.Complete(EmailStatus.Blocked, clock.GetUtcNow(), "recipient-unavailable");
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        if (await CheckEligibilityAsync(message, snapshot, cancellationToken) is null)
        {
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        DateTimeOffset now = clock.GetUtcNow();
        if (!options.CurrentValue.DispatchEnabled || message.DueAt <= now)
        {
            return;
        }

        message.BeginAttempt(now);
        await db.SaveChangesAsync(cancellationToken);

        // A retried commit can outlive the lease or a pause. Check ownership from the
        // database, then re-read preferences and the live route before calling the transport.
        if (!await db.EmailMessages.AnyAsync(m => m.Id == message.Id && m.Version == message.Version &&
            m.Status == EmailStatus.Dispatching, cancellationToken))
        {
            return;
        }

        RenderedMail? content;
        try
        {
            content = snapshot.IdentityOperationId is { } id
                ? await identity.ResolveAsync(id, message.TenantId.Value, snapshot.Purpose, snapshot.Destination,
                    snapshot.Policy, message.ExpiresAt, cancellationToken)
                : snapshot.Content ?? new RenderedMail(message.Content.Subject, message.Content.Body);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Rendering and credential validation happen before any transport call.
            message.Complete(EmailStatus.Blocked, clock.GetUtcNow(), "identity-content-unavailable");
            await db.SaveChangesAsync(cancellationToken);
            return;
        }
        DateTimeOffset? deadline = message.DueAt;
        EmailRoute? route = await CheckEligibilityAsync(message, snapshot, cancellationToken);
        now = clock.GetUtcNow();
        if (deadline <= now)
        {
            return;
        }
        if (route is not null)
        {
            if (content is null)
            {
                message.Complete(EmailStatus.Suppressed, now, "invalid-operation");
            }
            else if (!options.CurrentValue.DispatchEnabled)
            {
                message.PauseBeforeSend(now);
            }
            else
            {
                TransportResult result = await NotificationMetrics.SubmitAsync("email", message.RouteRevision,
                    () => adapter.SendAsync(route, snapshot.Destination.Mailbox,
                        content.Subject, content.Body, cancellationToken));
                message.Complete((EmailStatus)result.Status, clock.GetUtcNow(), result.Reason, result.RetryAfter);
            }
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<EmailRoute?> CheckEligibilityAsync(EmailMessage message, RecipientSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        string? reason = await eligibility.SuppressionAsync(snapshot, message.ContentDeadline, cancellationToken);
        EmailRoute? route = routes.Resolve(message.TenantId, snapshot.Purpose, snapshot.SenderProfile,
            snapshot.Policy, snapshot.NotificationType, message.RouteRevision);
        if (snapshot.SenderProfile == IdentityMail.Sender &&
            (snapshot.IdentityOperationId is null || !options.CurrentValue.IdentityEnabled))
        {
            message.Complete(EmailStatus.Blocked, clock.GetUtcNow(), "identity-disabled");
            return null;
        }
        if (route is null || route.Fingerprint() != message.RouteRevision)
        {
            message.Complete(EmailStatus.Blocked, clock.GetUtcNow(), "route-mismatch");
            return null;
        }
        if (!route.Enabled || reason is not null)
        {
            message.Complete(EmailStatus.Suppressed, clock.GetUtcNow(), reason ?? "route-disabled");
            return null;
        }
        return route;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Managed email {MessageId} needs reconciliation, status {Status}")]
    private static partial void LogNeedsAttention(ILogger logger, Guid messageId, EmailStatus status);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Another worker owns managed email {MessageId}")]
    private static partial void LogLostLease(ILogger logger, Guid messageId);
}
