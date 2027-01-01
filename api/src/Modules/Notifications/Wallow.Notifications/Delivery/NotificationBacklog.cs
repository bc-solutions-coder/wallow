using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Application.Channels.Email.Delivery;

namespace Wallow.Notifications.Infrastructure.Delivery;

/// <summary>Run before the host starts consumers. Reject an unsafe resume without
/// attempting a send, changing a receipt or contacting an external provider.</summary>
public sealed class NotificationBacklog(IDbContextFactory<NotificationsDbContext> factory,
    IOptions<ManagedEmailOptions> email, IOptions<ManagedSmsOptions> sms, IOptions<ManagedPushOptions> push)
{
    public async Task VerifyFenceAsync(string mode, bool paused, CancellationToken ct)
    {
        await using NotificationsDbContext db = await factory.CreateDbContextAsync(ct);
        if (!await db.Database.SqlQuery<bool>($"SELECT public.notification_ready({mode}, {paused}) AS \"Value\"").SingleAsync(ct))
        {
            throw new InvalidOperationException("Notification recovery or deployment preflight required.");
        }
    }

    public async Task VerifyAsync(CancellationToken ct)
    {
        await using NotificationsDbContext db = await factory.CreateDbContextAsync(ct);
        ManagedEmailOptions mail = email.Value;
        string[] tenant = await db.EmailMessages.IgnoreQueryFilters()
            .Where(m => m.OperationId != null && m.DueAt != null).Select(m => m.RouteRevision!).Distinct().ToArrayAsync(ct);
        string[] platform = await db.PlatformEmails.Where(m => m.DueAt != null)
            .Select(m => m.RouteRevision).Distinct().ToArrayAsync(ct);
        string[] texts = await db.WelcomeSms.IgnoreQueryFilters().Where(m => m.DueAt != null)
            .Select(m => m.RouteRevision!).Distinct().ToArrayAsync(ct);
        HashSet<string> authorized = mail.Routes.Concat(mail.PlatformRoutes).Concat(mail.RetiringRoutes)
            .Where(r => mail.IdentityEnabled || !IdentityMail.Owns(r.Purpose))
            .Select(r => r.Fingerprint()).ToHashSet(StringComparer.Ordinal);
        // A deliberately paused channel can keep admitting work. Verify pins on
        // resume, and reject removing a channel entirely while it still has work.
        bool emailSafe = mail.DispatchEnabled
            ? authorized.IsSupersetOf(tenant) && authorized.IsSupersetOf(platform)
            : mail.EnqueueEnabled || tenant.Length + platform.Length == 0;
        bool smsSafe = sms.Value.DispatchEnabled
            ? !texts.Except(sms.Value.Routes.Select(r => r.Fingerprint()), StringComparer.Ordinal).Any()
            : sms.Value.EnqueueEnabled || texts.Length == 0;
        if (!emailSafe || !smsSafe)
        {
            throw new InvalidOperationException("Pending notifications require the original authorized routes. Keep sends paused.");
        }

        // Changed or revoked device versions are handled as suppressions by the worker.
        // A still-current configuration with no enrolled native profile is a deployment error.
        IQueryable<PushDelivery> pending = db.PushDeliveries.IgnoreQueryFilters().Where(d => d.DueAt != null);
        if (!push.Value.DispatchEnabled && push.Value.EnqueueEnabled)
        {
            return;
        }
        if (!push.Value.DispatchEnabled && await pending.AnyAsync(ct))
        {
            throw new InvalidOperationException("Pending push requires a compatible dispatcher. Keep sends paused.");
        }
        string[] profiles = await db.TenantPushConfigurations.IgnoreQueryFilters()
            .Where(c => c.IsEnabled && c.Profile != null &&
                pending.Any(d => d.TenantId == c.TenantId && d.Platform == c.Platform))
            .Select(c => c.ProfileFingerprint!).Distinct().ToArrayAsync(ct);
        if (profiles.Except(push.Value.Routes.Select(r => r.Fingerprint()), StringComparer.Ordinal).Any())
        {
            throw new InvalidOperationException("Pending push requires enrolled profiles. Keep sends paused.");
        }
    }
}
