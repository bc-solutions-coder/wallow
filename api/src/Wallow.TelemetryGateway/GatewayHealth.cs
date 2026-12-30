using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Wallow.TelemetryGateway;

public sealed class GatewayHealth
{
    // Keys are fixed routes and numeric status codes, never client values.
    private readonly ConcurrentDictionary<(string Signal, int Status), long> _requests = new();
    private readonly ConcurrentDictionary<(string Signal, int Status), long> _collector = new();
    private readonly ConcurrentDictionary<string, Totals> _signals = new(StringComparer.Ordinal);
    private long _active;
    private long _bytes;

    private sealed class Totals
    {
        private long _forwardedBytes;
        private long _durationTicks;
        private long _responses;
        private long _rejected;
        private long _warnings;
        private long _invalid;

        internal void Forward(int bytes) => Interlocked.Add(ref _forwardedBytes, bytes);

        internal void Complete(TimeSpan elapsed)
        {
            Interlocked.Add(ref _durationTicks, elapsed.Ticks);
            Interlocked.Increment(ref _responses);
        }

        internal void Acknowledge(long rejected, bool warning)
        {
            Interlocked.Add(ref _rejected, rejected);
            if (rejected == 0 && warning) { Interlocked.Increment(ref _warnings); }
        }

        internal void Invalid() => Interlocked.Increment(ref _invalid);

        internal void Write(StringBuilder result, string signal)
        {
            result.Append(CultureInfo.InvariantCulture, $"wallow_gateway_forwarded_bytes_total{{signal=\"{signal}\"}} {Interlocked.Read(ref _forwardedBytes)}\n");
            result.Append(CultureInfo.InvariantCulture, $"wallow_gateway_collector_duration_seconds_sum{{signal=\"{signal}\"}} {TimeSpan.FromTicks(Interlocked.Read(ref _durationTicks)).TotalSeconds}\n");
            result.Append(CultureInfo.InvariantCulture, $"wallow_gateway_collector_duration_seconds_count{{signal=\"{signal}\"}} {Interlocked.Read(ref _responses)}\n");
            result.Append(CultureInfo.InvariantCulture, $"wallow_gateway_collector_rejected_total{{signal=\"{signal}\"}} {Interlocked.Read(ref _rejected)}\n");
            result.Append(CultureInfo.InvariantCulture, $"wallow_gateway_collector_warnings_total{{signal=\"{signal}\"}} {Interlocked.Read(ref _warnings)}\n");
            result.Append(CultureInfo.InvariantCulture, $"wallow_gateway_invalid_acknowledgements_total{{signal=\"{signal}\"}} {Interlocked.Read(ref _invalid)}\n");
        }
    }

    private Totals Signal(string signal) => _signals.GetOrAdd(signal, static _ => new Totals());

    internal void RecordForward(string signal, int bytes) => Signal(signal).Forward(bytes);

    internal void RecordCollector(string signal, int status, TimeSpan elapsed)
    {
        // Status zero means no HTTP response was received.
        _collector.AddOrUpdate((signal, status), 1, static (_, previous) => previous + 1);
        Signal(signal).Complete(elapsed);
    }

    internal void RecordAcknowledgement(string signal, long rejected, bool warning)
        => Signal(signal).Acknowledge(rejected, warning);

    internal void RecordInvalidAcknowledgement(string signal) => Signal(signal).Invalid();

    public void Observe(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            Interlocked.Increment(ref _active);
            bool failed = false;
            try
            {
                await next(context).ConfigureAwait(false);
            }
            catch (Exception)
            {
                failed = true;
                throw;
            }
            finally
            {
                Interlocked.Decrement(ref _active);
                int status = failed ? StatusCodes.Status500InternalServerError : context.Response.StatusCode;
                string signal = context.Request.Path.Value switch
                {
                    "/v1/logs" => "logs",
                    "/v1/traces" => "traces",
                    "/v1/metrics" => "metrics",
                    "/faro" => "faro",
                    _ => "other",
                };
                _requests.AddOrUpdate((signal, status), 1, static (_, previous) => previous + 1);
                Interlocked.Add(ref _bytes, context.Request.ContentLength ?? 0);
            }
        });
    }

    private void WriteCounters(StringBuilder result)
    {
        foreach (IGrouping<int, KeyValuePair<(string Signal, int Status), long>> group in _requests.GroupBy(pair => pair.Key.Status))
        {
            // Retain the original status-only aggregate for operators upgrading in place.
            result.Append(CultureInfo.InvariantCulture, $"wallow_gateway_requests_total{{status=\"{group.Key}\"}} {group.Sum(pair => pair.Value)}\n");
            foreach (((string signal, int status), long count) in group)
            {
                result.Append(CultureInfo.InvariantCulture, $"wallow_gateway_signal_requests_total{{signal=\"{signal}\",status=\"{status}\"}} {count}\n");
            }
        }
        foreach (((string signal, int status), long count) in _collector)
        {
            result.Append(CultureInfo.InvariantCulture, $"wallow_gateway_collector_responses_total{{signal=\"{signal}\",status=\"{status}\"}} {count}\n");
        }
        foreach ((string signal, Totals totals) in _signals)
        {
            totals.Write(result, signal);
        }
    }

    // The gateway owns this private catalog, so Grafana can discover services without active logs or Wallow.
    private static async Task WriteCatalogAsync(StringBuilder result, RegistryDb db, CancellationToken cancellationToken)
    {
        HashSet<(string, string, string)> seen = [];
        await foreach (string json in db.Registrations.AsNoTracking().Select(entry => entry.Desired).AsAsyncEnumerable()
            .WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            DesiredRegistration registration = JsonSerializer.Deserialize<DesiredRegistration>(json)!;
            if (registration.State == RegistrationState.Enabled && RegistrationValidation.IsValid(registration)
                && seen.Add((registration.ApplicationId, registration.ServerService, registration.BrowserService)))
            {
                result.Append(CultureInfo.InvariantCulture, $"wallow_gateway_registration_info{{service_namespace=\"{registration.ApplicationId}\",service_name=\"{registration.ServerService}\",browser_service=\"{registration.BrowserService}\"}} 1\n");
            }
        }
    }

    public WebApplication Create(string dataPath)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<RegistryDb>(options => options.UseSqlite($"Data Source={dataPath};Mode=ReadOnly;Default Timeout=1"));
        WebApplication app = builder.Build();
        app.MapGet("/metrics", async (RegistryDb db, CancellationToken cancellationToken) =>
        {
            StringBuilder result = new();
            WriteCounters(result);
            using Process process = Process.GetCurrentProcess();
            result.Append(CultureInfo.InvariantCulture, $"wallow_gateway_active_requests {Interlocked.Read(ref _active)}\nwallow_gateway_declared_bytes_total {Interlocked.Read(ref _bytes)}\nwallow_gateway_working_set_bytes {process.WorkingSet64}\nwallow_gateway_memory_limit_bytes {384 * 1024 * 1024}\n");
            DriveInfo drive = new(Path.GetDirectoryName(Path.GetFullPath(dataPath))!);
            result.Append(CultureInfo.InvariantCulture, $"wallow_storage_filesystem_size_bytes {drive.TotalSize}\nwallow_storage_filesystem_available_bytes {drive.AvailableFreeSpace}\n");
            if (File.Exists(dataPath))
            {
                try
                {
                    await WriteCatalogAsync(result, db, cancellationToken).ConfigureAwait(false);
                    result.Append("wallow_gateway_registry_up 1\n");
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    result.Append("wallow_gateway_registry_up 0\n");
                }
            }
            return Results.Text(result.ToString(), "text/plain; version=0.0.4");
        });
        return app;
    }
}
