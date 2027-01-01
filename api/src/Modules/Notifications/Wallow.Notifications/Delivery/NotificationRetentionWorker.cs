using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Delivery;

/// <summary>Expire content during dispatch pauses too. Never send, requeue or delete a managed operation.</summary>
public sealed partial class NotificationRetentionWorker(IDbContextFactory<NotificationsDbContext> factory,
    TimeProvider clock, ILogger<NotificationRetentionWorker> logger) : BackgroundService
{
    private const int Batch = 100;
    private readonly TenantRotation _mail = new();
    private readonly TenantRotation _sms = new();
    private readonly TenantRotation _push = new();
    private readonly TenantRotation _directSms = new();
    private readonly TenantRotation _directPush = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(TimeSpan.FromMinutes(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogSweepFailed(logger);
            }
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        DateTime cutoff = now.AddDays(-1).UtcDateTime;
        await using NotificationsDbContext db = await factory.CreateDbContextAsync(ct);
        db.SetTenant(default);

        // No cross-tenant materialization. Process each channel independently, including
        // imported terminal mail with a protected address still attached.
        await SweepAsync(db, _mail, db.EmailMessages.Where(m =>
                m.OperationId == null && m.CreatedAt <= cutoff && (m.ProtectedRecipient != null || m.To != null) ||
                m.OperationId != null && (m.DueAt == null && m.ProtectedRecipient != null ||
                    m.DueAt != null && (m.ExpiresAt <= now || m.ExpiresAt == null && m.CreatedAt <= cutoff) &&
                    (m.Status == EmailStatus.Pending || m.DueAt <= now))),
            (messages, _) =>
            {
                foreach (EmailMessage message in messages)
                {
                    message.EraseContent(now);
                }
                return Task.CompletedTask;
            }, ct);

        await SweepAsync(db, _sms, db.WelcomeSms.Where(m => m.ExpiresAt <= now && m.DueAt != null &&
            (m.Status == DeliveryStatus.Pending || m.DueAt <= now)), (messages, _) =>
        {
            foreach (WelcomeSms sms in messages)
            {
                sms.Apply(sms.Progress.Expire(now));
            }
            return Task.CompletedTask;
        }, ct);

        await SweepAsync(db, _push, db.PushDeliveries.Where(m => m.ExpiresAt <= now && m.DueAt != null &&
            (m.Status == DeliveryStatus.Pending || m.DueAt <= now)), async (messages, token) =>
        {
            foreach (IGrouping<Guid, PushDelivery> group in messages.GroupBy(m => m.SourceId))
            {
                // Read the concurrency token before siblings, as in dispatch. Tracking
                // ensures the new outcomes in this batch participate in aggregation.
                PushOperation operation = await db.PushOperations.AsTracking().SingleAsync(m => m.SourceId == group.Key, token);
                foreach (PushDelivery delivery in group)
                {
                    delivery.Apply(delivery.Progress.Expire(now));
                }
                List<PushDelivery> siblings = await db.PushDeliveries.AsTracking()
                    .Where(d => d.SourceId == group.Key).ToListAsync(token);
                operation.Aggregate(siblings.Select(d => d.Status));
            }
        }, ct);

        await SweepAsync(db, _directSms, db.SmsMessages.Where(m => m.CreatedAt <= cutoff &&
            (m.To.Value != "[redacted]" || m.Body != "[redacted]")), (messages, _) =>
        {
            foreach (SmsMessage sms in messages)
            {
                sms.EraseContent();
            }
            return Task.CompletedTask;
        }, ct);
        await SweepAsync(db, _directPush, db.PushMessages.Where(m => m.CreatedAt <= cutoff &&
            (m.Title != "[redacted]" || m.Body != "[redacted]" || m.ClickPath != null)), (messages, _) =>
        {
            foreach (PushMessage push in messages)
            {
                push.EraseContent();
            }
            return Task.CompletedTask;
        }, ct);

        db.SetTenant(default);
        List<PlatformEmail> platform = await db.PlatformEmails.AsTracking()
            .Where(m => m.DueAt == null && m.ProtectedDestination != "" ||
                m.DueAt != null && m.ExpiresAt <= now && (m.Status == EmailStatus.Pending || m.DueAt <= now))
            .OrderBy(m => m.ExpiresAt).Take(Batch).ToListAsync(ct);
        foreach (PlatformEmail message in platform)
        {
            message.Apply(message.DueAt is null ? message.Progress : message.Progress.Expire(now));
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task SweepAsync<T>(NotificationsDbContext db, TenantRotation rotation, IQueryable<T> query,
        Func<List<T>, CancellationToken, Task> erase, CancellationToken ct) where T : class, ITenantScoped
    {
        TenantId[] tenants = await rotation.NextAsync(query.IgnoreQueryFilters().Select(m => m.TenantId).Distinct(), ct);
        foreach (TenantId tenant in tenants)
        {
            try
            {
                db.SetTenant(tenant);
                List<T> messages = await query.AsTracking().Take(Batch).ToListAsync(ct);
                await erase(messages, ct);
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                // A live worker or another retention sweep won. Re-evaluate next minute.
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                LogSweepFailed(logger);
            }
            finally
            {
                db.ChangeTracker.Clear();
                db.SetTenant(default);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Notification retention sweep failed")]
    private static partial void LogSweepFailed(ILogger logger);
}
