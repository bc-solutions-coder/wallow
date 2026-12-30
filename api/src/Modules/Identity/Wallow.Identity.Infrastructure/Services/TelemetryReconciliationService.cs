using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Identity;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel;

namespace Wallow.Identity.Infrastructure.Services;

public sealed partial class TelemetryReconciliationService(IServiceScopeFactory scopes, IConfiguration configuration,
    TimeProvider clock, ILogger<TelemetryReconciliationService> logger) : BackgroundService
{
    private sealed record PendingRevision(RegisteredClientId Id, long Revision, TelemetryAccessState AccessState, DateTimeOffset NextAttemptAt);
    private sealed record Backlog(long Pending, long Revocations, DateTimeOffset? Oldest, DateTimeOffset CheckedAt);
    private readonly Dictionary<(RegisteredClientId Id, long Revision), DateTimeOffset> _observed = [];
    private volatile Backlog? _backlog;

    // Returning no point for a stale or failed query prevents an unavailable control plane
    // being represented by a healthy zero. No registration identifiers become dimensions.
    private IEnumerable<Measurement<long>> Count(bool revocations)
    {
        if (_backlog is { } state && clock.GetUtcNow() - state.CheckedAt < TimeSpan.FromSeconds(30))
        {
            yield return new(revocations ? state.Revocations : state.Pending);
        }
    }

    private IEnumerable<Measurement<double>> Oldest()
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (_backlog is { } state && now - state.CheckedAt < TimeSpan.FromSeconds(30))
        {
            if (state.Pending == 0) { yield return new(0); }
            else if (state.Oldest is { } oldest) { yield return new(Math.Max(0, (now - oldest).TotalSeconds)); }
        }
    }

    private async Task MeasureAsync(IdentityDbContext db, DateTimeOffset now, CancellationToken token)
    {
        // NextAttemptAt moves on retries. Remember first sighting for each pending revision,
        // even during backoff. This gives a lower bound across process restarts without a migration.
        const int limit = 10_000;
        IQueryable<TelemetryRegistration> pending = db.TelemetryRegistrations
            .Where(r => r.AcknowledgedRevision != r.Revision);
        List<PendingRevision> rows = await pending
            .Select(r => new PendingRevision(r.Id, r.Revision, r.AccessState, r.NextAttemptAt))
            .Take(limit + 1).ToListAsync(token);
        if (rows.Count > limit)
        {
            // Keep the counts exact, with no age point when first sightings cannot be tracked.
            _observed.Clear();
            _backlog = new(await pending.LongCountAsync(token),
                await pending.LongCountAsync(r => r.AccessState != TelemetryAccessState.Enabled, token), null, now);
            return;
        }

        HashSet<(RegisteredClientId Id, long Revision)> current = [];
        DateTimeOffset? oldest = null;
        long revocations = 0;
        foreach (PendingRevision row in rows)
        {
            if (row.AccessState != TelemetryAccessState.Enabled) { revocations++; }
            (RegisteredClientId Id, long Revision) key = (row.Id, row.Revision);
            current.Add(key);
            _observed.TryAdd(key, row.NextAttemptAt < now ? row.NextAttemptAt : now);
            if (oldest is null || _observed[key] < oldest) { oldest = _observed[key]; }
        }
        foreach ((RegisteredClientId Id, long Revision) key in _observed.Keys)
        {
            if (!current.Contains(key)) { _observed.Remove(key); }
        }
        _backlog = new(rows.Count, revocations, oldest, now);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using Meter meter = Diagnostics.CreateMeter("Identity.Provisioning");
        ObservableGauge<long> pending = meter.CreateObservableGauge("wallow.telemetry.provisioning.pending", () => Count(false));
        ObservableGauge<long> revoked = meter.CreateObservableGauge("wallow.telemetry.provisioning.revocations", () => Count(true));
        ObservableGauge<double> age = meter.CreateObservableGauge("wallow.telemetry.provisioning.oldest", Oldest, "s",
            "Age of the oldest observed pending revision");
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(10), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            bool provision = !string.IsNullOrWhiteSpace(configuration["Telemetry:ControlEndpoint"]);
            bool measure = pending.Enabled || revoked.Enabled || age.Enabled;
            if (!provision && !measure) { continue; }

            try
            {
                await using AsyncServiceScope scope = scopes.CreateAsyncScope();
                IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
                if (provision)
                {
                    DateTimeOffset now = clock.GetUtcNow();
                    List<RegisteredClientId> due = await db.TelemetryRegistrations
                        .Where(e => e.NextAttemptAt <= now).OrderBy(e => e.NextAttemptAt)
                        .Select(e => e.Id).Take(100).ToListAsync(stoppingToken);
                    TelemetryProvisioner provisioner = scope.ServiceProvider.GetRequiredService<TelemetryProvisioner>();
                    foreach (RegisteredClientId id in due)
                    {
                        await provisioner.ReconcileAsync(id.Value, stoppingToken);
                        db.ChangeTracker.Clear();
                    }
                }
                // Diagnostics cannot prevent a pending grant or revocation from being attempted.
                if (measure) { await MeasureAsync(db, clock.GetUtcNow(), stoppingToken); }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _backlog = null;
                LogReconciliationFailed(ex.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Telemetry reconciliation will retry after {FailureType}")]
    private partial void LogReconciliationFailed(string failureType);
}
