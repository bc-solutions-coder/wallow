using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;

namespace Wallow.Notifications.Infrastructure.Delivery;

// No request, destination, exception text, tenant ID, configured name or user-supplied
// value may become a dimension. Push uses the pinned routing version, including Web Push.
internal static class NotificationMetrics
{
    private static readonly Meter _meter = new("Wallow.Notifications");
    private static readonly Counter<long> _attempts = _meter.CreateCounter<long>("wallow.notifications.submissions");
    private static readonly Counter<long> _reviews = _meter.CreateCounter<long>("wallow.notifications.alerts");
    private static readonly Histogram<double> _latency = _meter.CreateHistogram<double>("wallow.notifications.duration", "s");
    private static readonly SemaphoreSlim _sharedUploads = new(4);

    internal static string Route(string? revision) => revision is null
        ? "unrouted"
        : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(revision)).AsSpan(0, 8));

    internal static void Review(string channel, string route, string outcome) =>
        _reviews.Add(1, new("channel", channel), new("route", route), new("outcome", outcome));

    internal static async Task<TransportResult> SubmitAsync(string channel, string? revision, Func<Task<TransportResult>> send)
    {
        bool shared = channel == "shared-email";
        long start = Stopwatch.GetTimestamp();
        string outcome = "unknown";
        bool admitted = !shared || _sharedUploads.Wait(0);
        try
        {
            if (!admitted)
            {
                outcome = "saturated";
                return new(DeliveryStatus.Blocked, "shared-capacity");
            }
            TransportResult result = await send();
            outcome = result.Status switch
            {
                DeliveryStatus.Accepted => "accepted",
                DeliveryStatus.Pending => "retry",
                DeliveryStatus.Suppressed => "suppressed",
                DeliveryStatus.Unknown => "unknown",
                _ => "rejected"
            };
            return result;
        }
        finally
        {
            if (admitted && shared)
            {
                _sharedUploads.Release();
            }
            TagList tags = new() { { "channel", channel }, { "route", Route(revision) }, { "outcome", outcome } };
            _latency.Record(Stopwatch.GetElapsedTime(start).TotalSeconds, tags);
            _attempts.Add(1, tags);
        }
    }
}

internal sealed partial class NotificationHealthWorker(IDbContextFactory<NotificationsDbContext> factory,
    TimeProvider clock, ILogger<NotificationHealthWorker> logger) : BackgroundService
{
    private readonly Meter _meter = new("Wallow.Notifications");
    private volatile Sample[] _samples = [];
    private long _lastSuccess;

    internal long QueueReady()
    {
        long ticks = Volatile.Read(ref _lastSuccess);
        return ticks > 0 && clock.GetUtcNow().UtcTicks - ticks < TimeSpan.FromMinutes(3).Ticks ? 1 : 0;
    }
    private Dictionary<(string Channel, string Route, string Outcome), long> _alerts = [];
    internal sealed record Sample(string Channel, string? Revision, string Outcome, long Total,
        long Retries, DateTimeOffset? Oldest);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _meter.CreateObservableGauge("wallow.notifications.queue_ready", QueueReady);
        _meter.CreateObservableGauge("wallow.notifications.deliveries", () => Observe(s => s.Total));
        _meter.CreateObservableGauge("wallow.notifications.retries", () => Observe(s => s.Retries));
        _meter.CreateObservableGauge("wallow.notifications.oldest_pending", () => Observe(Age), "s");
        using PeriodicTimer timer = new(TimeSpan.FromMinutes(1), clock);
        do
        {
            try
            {
                await RefreshAsync(stoppingToken);
            }
            catch (Exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Preserve the last snapshot. Its age and readiness indicate a blind spot.
                Volatile.Write(ref _lastSuccess, 0);
                LogUnavailable(logger);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public override void Dispose()
    {
        _meter.Dispose();
        base.Dispose();
    }

    private long Age(Sample sample) => sample.Oldest is { } oldest
        ? Math.Max(0, (long)(clock.GetUtcNow() - oldest).TotalSeconds)
        : 0;

    private IEnumerable<Measurement<long>> Observe(Func<Sample, long> select) => _samples.Select(s =>
        new Measurement<long>(select(s), new("channel", s.Channel), new("route", NotificationMetrics.Route(s.Revision)),
            new("outcome", s.Outcome)));

    // Keep open leases and all Unknown receipts in view, including an attempt
    // discovered after the 24-hour admission window by the retention sweep.
    internal async Task<Sample[]> RefreshAsync(CancellationToken ct)
    {
        await using NotificationsDbContext db = await factory.CreateDbContextAsync(ct);
        Sample[] samples = await db.Database.SqlQueryRaw<Sample>("""
            WITH attempts AS (
                SELECT 'email' channel, route_revision, status, retry_count, created_at queued, due_at
                FROM notifications.email_messages WHERE operation_id IS NOT NULL
                UNION ALL
                SELECT 'identity', route_revision, status, retry_count, queued_at, due_at
                FROM notifications.platform_email_messages
                UNION ALL
                SELECT 'sms', route_revision, status, attempts, queued_at, due_at
                FROM notifications.welcome_sms
                UNION ALL
                SELECT 'push', d.route_revision, d.status, d.attempts, o.created_at, d.due_at
                FROM notifications.push_deliveries d JOIN notifications.push_operations o USING (tenant_id, source_id)
            )
            SELECT channel AS "Channel", route_revision AS "Revision",
                CASE WHEN status IN ('Failed','Blocked') THEN 'rejected'
                     WHEN status IN ('Pending','Claimed','Dispatching') THEN 'pending'
                     WHEN status = 'Accepted' THEN 'accepted'
                     WHEN status = 'Suppressed' THEN 'suppressed'
                     ELSE 'unknown' END AS "Outcome",
                count(*) AS "Total", sum(greatest(retry_count - 1, 0)) AS "Retries",
                min(queued) FILTER (WHERE due_at IS NOT NULL) AS "Oldest"
            FROM attempts WHERE due_at IS NOT NULL OR status = 'Unknown' OR queued > now() - interval '24 hours'
            GROUP BY 1, 2, 3
            """).ToArrayAsync(ct);
        Publish(samples);
        return samples;
    }

    internal void Publish(Sample[] samples)
    {
        foreach ((string Channel, string Route, string Outcome) alert in CheckAlerts(samples))
        {
            NotificationMetrics.Review(alert.Channel, alert.Route, alert.Outcome);
            LogAttention(logger, alert.Channel, alert.Route, alert.Outcome);
        }
        _samples = samples;
        Volatile.Write(ref _lastSuccess, clock.GetUtcNow().UtcTicks);
    }

    // Emit on a rising count or a newly overdue queue. A persistent incident
    // remains visible in the gauges without repeating the same warning each minute.
    internal List<(string Channel, string Route, string Outcome)> CheckAlerts(IEnumerable<Sample> samples)
    {
        Dictionary<(string Channel, string Route, string Outcome), long> active = [];
        List<(string Channel, string Route, string Outcome)> raised = [];
        foreach (Sample sample in samples)
        {
            bool overdue = sample.Outcome == "pending" && Age(sample) >= 120;
            if (!overdue && sample.Outcome is not ("unknown" or "rejected"))
            {
                continue;
            }
            (string Channel, string Route, string Outcome) key = (sample.Channel, NotificationMetrics.Route(sample.Revision), overdue ? "overdue" : sample.Outcome);
            long count = overdue ? 1 : sample.Total;
            active[key] = count;
            if (count > _alerts.GetValueOrDefault(key))
            {
                raised.Add(key);
            }
        }
        _alerts = active;
        return raised;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notification review required for {Channel} route {Route} ({Outcome})")]
    private static partial void LogAttention(ILogger logger, string channel, string route, string outcome);

    [LoggerMessage(Level = LogLevel.Error, Message = "Notification queue metrics unavailable")]
    private static partial void LogUnavailable(ILogger logger);
}
