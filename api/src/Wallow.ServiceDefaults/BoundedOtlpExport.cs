using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Collector.Trace.V1;

namespace Wallow.ServiceDefaults;

/// <summary>Local delivery evidence, independent of the collector. Acknowledgement is not storage.</summary>
public sealed record SignalDelivery(string Signal, long ReservedBytes, TimeSpan Oldest, long Attempts, long Accepted,
    long Rejected, long Warnings, long Retries, long Overflow, long Invalid, long Expired, long Permanent, long Unknown);

/// <summary>
/// The SDK owns all three queues, encoding and metric splitting. Reserve conservative wire-size
/// slots before enqueueing because the SDK caps counts only. Logs and spans each reserve at most
/// 64 × 16 KiB. Each exporter has at most one 1 MiB encoded request in flight and one
/// retry payload (512 KiB for 32 logs or spans, 1 MiB for metrics). The rest of the 8 MiB
/// budget covers bounded acknowledgement bodies and framing.
/// </summary>
[SuppressMessage("Reliability", "CA2000", Justification = "The SDK processors and metric reader own and dispose their exporters.")]
public sealed class TelemetryDelivery : IHostedService, IDisposable
{
    internal const int SlotBytes = 16 * 1024;
    internal const int Slots = 64;
    internal const int RequestBytes = 1024 * 1024;
    internal const int BudgetMs = 5000;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<SignalBudget> _signals = [];
    private readonly List<Func<int, bool>> _flush = [];
    private readonly List<Func<int, bool>> _shutdown = [];

    public IReadOnlyList<SignalDelivery> Snapshot() => _signals.Select(item => item.Snapshot()).ToArray();

    internal BaseProcessor<Activity> Traces(TelemetryOptions settings)
    {
        SignalBudget budget = Register("traces", settings);
        TraceProcessor processor = new(new OtlpTraceExporter(Exporter(settings, budget)), budget);
        _flush.Add(processor.ForceFlush);
        _shutdown.Add(processor.Shutdown);
        return processor;
    }

    internal BaseProcessor<LogRecord> Logs(TelemetryOptions settings)
    {
        SignalBudget budget = Register("logs", settings);
        LogProcessor processor = new(new OtlpLogExporter(Exporter(settings, budget)), budget);
        _flush.Add(processor.ForceFlush);
        _shutdown.Add(processor.Shutdown);
        return processor;
    }

    internal MetricReader Metrics(TelemetryOptions settings)
    {
        SignalBudget budget = Register("metrics", settings);
        PeriodicExportingMetricReader reader = new(new OtlpMetricExporter(Exporter(settings, budget)),
            exportIntervalMilliseconds: RandomNumberGenerator.GetInt32(14000, 16001), exportTimeoutMilliseconds: BudgetMs);
        _flush.Add(reader.Collect);
        _shutdown.Add(reader.Shutdown);
        return reader;
    }

    private SignalBudget Register(string signal, TelemetryOptions settings)
    {
        SignalBudget budget = new(signal, settings.Protocol == OtlpExportProtocol.HttpProtobuf);
        _signals.Add(budget);
        return budget;
    }

    private OtlpExporterOptions Exporter(TelemetryOptions settings, SignalBudget budget)
    {
        OtlpExporterOptions exporter = new()
        {
            Protocol = settings.Protocol,
            Endpoint = settings.Destination(budget.Signal)!,
            TimeoutMilliseconds = BudgetMs,
            Compression = OtlpExportCompression.None,
            MaxRequestSizeBytes = RequestBytes,
            MaxResponseSizeBytes = 64 * 1024,
            Headers = settings.Protocol == OtlpExportProtocol.HttpProtobuf ? null : string.Join(',', settings.Headers.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}")),
        };
        if (settings.Protocol == OtlpExportProtocol.HttpProtobuf)
        {
            exporter.HttpClientFactory = () => new HttpClient(new AcknowledgementHandler(budget, settings.Headers, _stop.Token))
            {
                Timeout = TimeSpan.FromMilliseconds(BudgetMs),
                MaxResponseContentBufferSize = 64 * 1024,
            };
        }
        return exporter;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task FlushAsync(CancellationToken cancellationToken) => DrainAsync(_flush, cancellationToken);

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _stop.CancelAfter(BudgetMs);
        try { await DrainAsync(_shutdown, cancellationToken).ConfigureAwait(false); }
        finally { await _stop.CancelAsync().ConfigureAwait(false); }
    }

    private static async Task DrainAsync(List<Func<int, bool>> actions, CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(BudgetMs);
        try
        {
            await Task.WhenAll(actions.Select(action => Task.Run(() => action(BudgetMs), deadline.Token)))
                .WaitAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
    }

    public void Dispose() => _stop.Dispose();

    private sealed class TraceProcessor(OtlpTraceExporter exporter, SignalBudget budget)
        : BatchActivityExportProcessor(exporter, Slots, RandomNumberGenerator.GetInt32(1500, 2501), BudgetMs, 32)
    {
        public override void OnEnd(Activity data)
        {
            if (!data.Recorded) { return; }
            try
            {
                if (!TelemetryPrivacy.Prepare(data))
                {
                    budget.InvalidRecord();
                    return;
                }
                if (budget.Admit()) { base.OnEnd(data); }
            }
            catch (Exception) { budget.InvalidRecord(); }
        }
    }

    private sealed class LogProcessor(OtlpLogExporter exporter, SignalBudget budget)
        : BatchLogRecordExportProcessor(exporter, Slots, RandomNumberGenerator.GetInt32(1500, 2501), BudgetMs, 32)
    {
        private readonly ConditionalWeakTable<Exception, object> _exceptions = new();

        public override void OnEnd(LogRecord data)
        {
            try
            {
                if (TelemetryPrivacy.Prepare(data, _exceptions) && budget.Admit()) { base.OnEnd(data); }
            }
            catch (Exception) { budget.InvalidRecord(); }
        }
    }
}

internal sealed class SignalBudget(string signal, bool observeHttp)
{
    private readonly Queue<long> _starts = new();
    private long _bytes;
    private long _attempts;
    private long _accepted;
    private long _rejected;
    private long _warnings;
    private long _retries;
    private long _overflow;
    private long _invalid;
    private long _expired;
    private long _permanent;
    private long _unknown;

    public string Signal { get; } = signal;

    public bool Admit()
    {
        // Direct gRPC has its own SDK queue of the same size and no HTTP acknowledgement hook.
        if (!observeHttp) { return true; }
        lock (_starts)
        {
            if (_starts.Count == TelemetryDelivery.Slots)
            {
                _overflow++;
                return false;
            }
            _starts.Enqueue(Stopwatch.GetTimestamp());
            return true;
        }
    }

    public void Sending(int bytes) => Interlocked.Exchange(ref _bytes, bytes);
    public void InvalidRecord() => Interlocked.Increment(ref _invalid);
    public void Attempt(bool retry)
    {
        Interlocked.Increment(ref _attempts);
        if (retry) { Interlocked.Increment(ref _retries); }
    }

    public void Complete(int count, Outcome outcome, long rejected = 0, bool warning = false)
    {
        lock (_starts)
        {
            _bytes = 0;
            if (Signal != "metrics")
            {
                for (int i = 0; i < count && _starts.Count > 0; i++) { _starts.Dequeue(); }
            }
            switch (outcome)
            {
                case Outcome.Acknowledged:
                    _accepted += count - rejected;
                    _rejected += rejected;
                    if (warning) { _warnings++; }
                    break;
                case Outcome.Permanent: _permanent += count; break;
                case Outcome.Expired: _expired += count; break;
                case Outcome.Unknown: _unknown += count; break;
                default: throw new ArgumentOutOfRangeException(nameof(outcome));
            }
        }
    }

    public SignalDelivery Snapshot()
    {
        lock (_starts)
        {
            return new(Signal, (_starts.Count * TelemetryDelivery.SlotBytes) + _bytes,
                _starts.TryPeek(out long time) ? Stopwatch.GetElapsedTime(time) : TimeSpan.Zero,
                _attempts, _accepted, _rejected, _warnings, _retries, _overflow, _invalid, _expired, _permanent, _unknown);
        }
    }
}

internal enum Outcome { Unknown, Acknowledged, Permanent, Expired }

/// <summary>
/// SDK 1.22 exposes queue completion but not the rejected item count and has no stable retry
/// option. This is the only HTTP retry owner. Remove when both hooks become available upstream.
/// </summary>
[SuppressMessage("Reliability", "CA2000", Justification = "DelegatingHandler owns its inner socket handler.")]
internal sealed class AcknowledgementHandler(SignalBudget budget, IReadOnlyDictionary<string, string> headers, CancellationToken stopping)
    : DelegatingHandler(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
    })
{
    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
        SendAsync(request, cancellationToken).GetAwaiter().GetResult();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping, cancellationToken);
        deadline.CancelAfter(TelemetryDelivery.BudgetMs);
        CancellationToken token = deadline.Token;
        long start = Stopwatch.GetTimestamp();
        byte[] payload = await request.Content!.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        int count = Count(budget.Signal, payload);
        budget.Sending(payload.Length);
        Outcome outcome = Outcome.Unknown;
        long rejected = 0;
        bool warning = false;
        try
        {
            if (payload.Length > TelemetryDelivery.RequestBytes)
            {
                outcome = Outcome.Permanent;
                return new HttpResponseMessage(HttpStatusCode.RequestEntityTooLarge);
            }

            for (int attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                using HttpRequestMessage copy = new(HttpMethod.Post, request.RequestUri);
                copy.Content = new ReadOnlyMemoryContent(payload);
                copy.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-protobuf");
                foreach ((string key, IEnumerable<string> values) in request.Headers)
                {
                    copy.Headers.TryAddWithoutValidation(key, values);
                }

                foreach ((string key, string value) in headers)
                {
                    copy.Headers.TryAddWithoutValidation(key, value);
                }

                budget.Attempt(attempt != 0);
                HttpResponseMessage? response = null;
                try
                {
                    response = await base.SendAsync(copy, token).ConfigureAwait(false);
                    if (response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NoContent)
                    {
                        await response.Content.LoadIntoBufferAsync(64 * 1024, token).ConfigureAwait(false);
                        byte[] bytes = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
                        if (bytes.Length != 0 && response.Content.Headers.ContentType?.MediaType != "application/x-protobuf")
                        {
                            throw new InvalidDataException("Unexpected OTLP acknowledgement type.");
                        }
                        (long refused, bool warned) = Acknowledgement(budget.Signal, bytes);
                        if (refused < 0 || refused > count) { throw new InvalidDataException("Invalid OTLP rejection count."); }
                        (rejected, warning, outcome) = (refused, warned, Outcome.Acknowledged);
                        return response;
                    }
                    if ((int)response.StatusCode is not (429 or 502 or 503 or 504))
                    {
                        outcome = Outcome.Permanent;
                        return response;
                    }
                }
                catch (HttpRequestException ex) when (response is null && ex.HttpRequestError is
                    HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError)
                {
                    // A connection could not be established. Disconnects after a possible write remain unknown.
                }
                catch
                {
                    response?.Dispose();
                    throw;
                }

                RetryConditionHeaderValue? retry = response?.Headers.RetryAfter;
                response?.Dispose();
                TimeSpan delay = retry?.Delta ?? retry?.Date - DateTimeOffset.UtcNow
                    ?? TimeSpan.FromMilliseconds(RandomNumberGenerator.GetInt32(100, 250) << attempt);
                if (attempt >= 3 || delay + Stopwatch.GetElapsedTime(start) >= TimeSpan.FromMilliseconds(TelemetryDelivery.BudgetMs))
                {
                    outcome = Outcome.Expired;
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                }
                // Timers can wake early. Retry-After is a minimum even on the last millisecond.
                long waitStarted = Stopwatch.GetTimestamp();
                TimeSpan remaining = delay;
                do
                {
                    int milliseconds = (int)Math.Max(1, Math.Ceiling(remaining.TotalMilliseconds));
                    await Task.Delay(milliseconds, token).ConfigureAwait(false);
                    remaining = delay - Stopwatch.GetElapsedTime(waitStarted);
                }
                while (remaining > TimeSpan.Zero);
            }
        }
        finally { budget.Complete(count, outcome, rejected, warning); }
    }

    private static int Count(string signal, byte[] payload) => signal switch
    {
        "traces" => ExportTraceServiceRequest.Parser.ParseFrom(payload).ResourceSpans
            .SelectMany(r => r.ScopeSpans).Sum(s => s.Spans.Count),
        "logs" => ExportLogsServiceRequest.Parser.ParseFrom(payload).ResourceLogs
            .SelectMany(r => r.ScopeLogs).Sum(s => s.LogRecords.Count),
        "metrics" => ExportMetricsServiceRequest.Parser.ParseFrom(payload).ResourceMetrics
            .SelectMany(r => r.ScopeMetrics).SelectMany(s => s.Metrics)
            .Sum(m => m.Sum?.DataPoints.Count ?? m.Gauge?.DataPoints.Count ?? m.Histogram?.DataPoints.Count
                ?? m.ExponentialHistogram?.DataPoints.Count ?? m.Summary?.DataPoints.Count ?? 0),
        _ => throw new ArgumentOutOfRangeException(nameof(signal)),
    };

    internal static (long Rejected, bool Warning) Acknowledgement(string signal, byte[] payload) => signal switch
    {
        "traces" => ExportTraceServiceResponse.Parser.ParseFrom(payload).PartialSuccess is { } t
            ? (t.RejectedSpans, t.ErrorMessage.Length > 0)
            : default,
        "logs" => ExportLogsServiceResponse.Parser.ParseFrom(payload).PartialSuccess is { } l
            ? (l.RejectedLogRecords, l.ErrorMessage.Length > 0)
            : default,
        "metrics" => ExportMetricsServiceResponse.Parser.ParseFrom(payload).PartialSuccess is { } m
            ? (m.RejectedDataPoints, m.ErrorMessage.Length > 0)
            : default,
        _ => throw new ArgumentOutOfRangeException(nameof(signal)),
    };
}
