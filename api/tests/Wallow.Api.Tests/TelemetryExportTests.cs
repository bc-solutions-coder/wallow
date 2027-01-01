using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Collector.Trace.V1;
using OpenTelemetry.Proto.Logs.V1;
using OpenTelemetry.Proto.Metrics.V1;
using OpenTelemetry.Proto.Trace.V1;
using Serilog;
using Wallow.ServiceDefaults;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace Wallow.Api.Tests;

[CollectionDefinition(nameof(TelemetryExportTests), DisableParallelization = true)]
public sealed class ExportCollection;

[Collection(nameof(TelemetryExportTests))]
public sealed class TelemetryExportTests
{
    private static readonly Action<ILogger, int, string, Exception?> _work = LoggerMessage.Define<int, string>(
        LogLevel.Information, new EventId(101, "work.started"), "Attempt {Attempt} with {PrivateMessage}");
    private static readonly Action<ILogger, Exception?> _failed = LoggerMessage.Define(
        LogLevel.Error, new EventId(102, "exception.unexpected"), "PRIVATE-EXCEPTION");

    private static WebApplicationBuilder Builder(OtlpTestReceiver receiver, string ratio)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        // The test output also contains the API's production settings. Use a controlled
        // source so host log filters and deployment endpoints cannot affect wire assertions.
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.Configuration["Logging:LogLevel:Default"] = "Information";
        builder.Configuration["Logging:LogLevel:Microsoft"] = "Warning";
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Configuration["OTEL_SDK_DISABLED"] = "false";
        builder.Configuration["Telemetry:Export:Endpoint"] = receiver.Endpoint.AbsoluteUri;
        builder.Configuration["Telemetry:Export:Credential"] = "test.credential";
        builder.Configuration["Telemetry:Export:Environment"] = "test";
        builder.Configuration["Telemetry:Export:Release"] = "proof";
        builder.Configuration["OTEL_TRACES_SAMPLER_ARG"] = ratio;
        builder.Configuration["Logging:NamespacePrefix"] = "Fork";
        return builder;
    }

    [Theory]
    [InlineData("0", "01", false)]
    [InlineData("1", "00", false)]
    [InlineData("0", "01", true)]
    [InlineData("1", "00", true)]
    public async Task HostingAppliesTrustBeforeStartingActivity(string ratio, string flags, bool trusted)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using OtlpTestReceiver receiver = await OtlpTestReceiver.StartAsync(token);
        WebApplicationBuilder builder = Builder(receiver, ratio);
        builder.Configuration["WALLOW_OTLP_TRUSTED_PROXIES"] = trusted ? "127.0.0.1" : null;
        builder.Configuration["WALLOW_OTLP_OWNED_ORIGINS"] = "https://web.example.org";
        builder.AddServiceDefaults();
        await using WebApplication app = builder.Build();
        app.MapPost("/v1/{resource}", (HttpContext context) =>
        {
            if (context.Request.Headers.ContainsKey("baggage") || context.Request.Headers.ContainsKey("tracestate"))
            {
                return "leak";
            }
            return $"{Activity.Current?.TraceId}-{Activity.Current?.Recorded}";
        });
        await app.StartAsync(token);
        using HttpClient caller = new() { BaseAddress = new Uri(app.Urls.Single()) };
        async Task<string> SendAsync(string path, string parent)
        {
            using IDisposable suppressed = SuppressInstrumentationScope.Begin();
            using HttpRequestMessage request = new(HttpMethod.Post, path);
            request.Headers.Add("traceparent", parent);
            request.Headers.Add("Origin", "https://web.example.org");
            request.Headers.Add("baggage", "tenant=PRIVATE");
            request.Headers.Add("tracestate", "external=PRIVATE");
            using HttpResponseMessage response = await caller.SendAsync(request, token);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(token);
        }
        string traceId = ActivityTraceId.CreateRandom().ToHexString();
        string traceParent = $"00-{traceId}-{ActivitySpanId.CreateRandom()}-{flags}";
        string invalidTraceId = default(ActivityTraceId).ToHexString();
        string[] results = await Task.WhenAll(
            SendAsync("/v1/inquiries", traceParent),
            SendAsync("/v1/other", traceParent),
            SendAsync("/v1/inquiries", $"00-{invalidTraceId}-{default(ActivitySpanId)}-01"));
        bool expected = trusted ? flags == "01" : ratio == "1";
        results[0].Should().Be($"{traceId}-{expected}");
        results[1].StartsWith(traceId, StringComparison.Ordinal).Should().Be(trusted);
        results[2].Should().NotStartWith(invalidTraceId).And.EndWith($"-{ratio == "1"}");
    }

    [Fact]
    public async Task HttpClientFactoryStripsAllContextAcrossRedirectToExternalDestination()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using OtlpTestReceiver receiver = await OtlpTestReceiver.StartAsync(token);
        WebApplicationBuilder target = WebApplication.CreateSlimBuilder();
        target.WebHost.UseUrls("http://127.0.0.1:0");
        target.Logging.ClearProviders();
        await using WebApplication external = target.Build();
        external.MapGet("/next", (HttpContext context) => string.Join(',', context.Request.Headers.Keys));
        await external.StartAsync(token);
        WebApplicationBuilder start = WebApplication.CreateSlimBuilder();
        start.WebHost.UseUrls("http://127.0.0.1:0");
        start.Logging.ClearProviders();
        await using WebApplication owned = start.Build();
        string? parent = null;
        owned.MapGet("/start", (HttpContext context) =>
        {
            parent = context.Request.Headers["traceparent"].ToString();
            return Results.Redirect(external.Urls.Single() + "/next");
        });
        await owned.StartAsync(token);
        WebApplicationBuilder builder = Builder(receiver, "1");
        builder.Configuration["WALLOW_OTLP_OWNED_ORIGINS"] = owned.Urls.Single();
        builder.AddServiceDefaults();
        await using WebApplication app = builder.Build();
        await app.StartAsync(token);
        using HttpClient caller = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
        using ActivitySource source = new("Fork");
        using Activity? operation = source.StartActivity("work");
        operation!.AddBaggage("tenant", "PRIVATE");
        string keys = await caller.GetStringAsync(owned.Urls.Single() + "/start", token);
        parent.Should().Contain(operation.TraceId.ToHexString());
        keys.ToLowerInvariant().Should().NotContain("traceparent").And.NotContain("tracestate").And.NotContain("baggage");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    public async Task ServerHistogramCountsEveryRequestAndNoJobsIndependentOfSampling(string ratio)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using OtlpTestReceiver receiver = await OtlpTestReceiver.StartAsync(token);
        WebApplicationBuilder builder = Builder(receiver, ratio);
        builder.AddServiceDefaults();
        builder.Host.UseSerilog((_, _, cfg) => cfg.MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning),
            preserveStaticLogger: true, writeToProviders: true);
        await using WebApplication app = builder.Build();
        ILogger log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Fork.Example");
        app.MapGet("/work/{id:int}", (int id) =>
        {
            Activity.Current?.SetTag("db.statement", "PRIVATE-SQL");
            if (id == 0)
            {
                _work(log, 42, "PRIVATE-EMAIL", null);
                InvalidOperationException error = new("PRIVATE-FAILURE");
                _failed(log, error);
                _failed(log, error);
            }
            return Results.StatusCode(id >= 90 ? 500 : 200);
        });
        await app.StartAsync(token);
        TelemetryDelivery delivery = app.Services.GetRequiredService<TelemetryDelivery>();
        using HttpClient caller = new() { BaseAddress = new Uri(app.Urls.Single()) };
        using ActivitySource source = new("Fork.Jobs");
        using Meter meter = new("Fork.Jobs");
        using Meter notificationMeter = new("Wallow.Notifications");
        Counter<long> jobs = meter.CreateCounter<long>("fork.jobs");
        using (SuppressInstrumentationScope.Begin())
        {
            using HttpResponseMessage warm = await caller.GetAsync("/work/-1", token);
            warm.EnsureSuccessStatusCode();
        }
        await delivery.FlushAsync(token);
        (long Count, long Failed) baseline = Totals(receiver);
        for (int index = 0; index < 100; index++)
        {
            using IDisposable suppressed = SuppressInstrumentationScope.Begin();
            using HttpResponseMessage result = await caller.GetAsync(
                FormattableString.Invariant($"/work/{index}?q=PRIVATE-QUERY"), token);
            ((int)result.StatusCode).Should().Be(index >= 90 ? 500 : 200);
            if (index % 20 == 19) { await delivery.FlushAsync(token); }
        }
        for (int index = 0; index < 25; index++)
        {
            using Activity? job = source.StartActivity("background.work");
            job?.SetTag("url.full", "https://example.org/reset?code=PRIVATE-LINK");
            job?.SetTag("http.request.header.authorization", "Bearer PRIVATE-CREDENTIAL");
            job?.SetTag("messaging.message.body", "PRIVATE-CONTENT");
            job?.AddEvent(new ActivityEvent("job.started"));
            jobs.Add(1);
        }
        TagList dimensions = new()
        {
            { "channel", "email" }, { "route", "0011223344556677" }, { "outcome", "unknown" },
            { "recipient", "PRIVATE-RECIPIENT@example.org" }, { "body", "PRIVATE-CONTENT" }
        };
        notificationMeter.CreateCounter<long>("wallow.notifications.alerts").Add(1, dimensions);
        notificationMeter.CreateObservableGauge("wallow.notifications.queue_ready", () => 1L);
        await delivery.FlushAsync(token);
        (long Count, long Failed) actual = Totals(receiver);
        (actual.Count - baseline.Count).Should().Be(100);
        (actual.Failed - baseline.Failed).Should().Be(10);
        Metrics(receiver).Last(m => m.Name == "fork.jobs").Sum.DataPoints.Single().AsInt.Should().Be(25);
        Metrics(receiver).Last(m => m.Name == "wallow.notifications.queue_ready").Gauge.DataPoints.Single().AsInt.Should().Be(1);
        Metrics(receiver).Last(m => m.Name == "wallow.notifications.alerts").Sum.DataPoints.Single()
            .Attributes.Select(a => a.Key).Should().BeEquivalentTo(["channel", "route", "outcome"]);
        OtlpTestReceiver.Receipt[] posts = receiver.Posts;
        posts.Should().OnlyContain(post => post.HasTestCredential && post.ContentType == "application/x-protobuf"
            && post.Bytes <= 1048576 && post.Encoding == "");
        string wire = string.Join('\n', posts.Select(p => p.Body.ToString()));
        wire.Should().NotContain("PRIVATE-").And.NotContain("test.credential");
        Span[] spans = posts.Select(p => p.Body).OfType<ExportTraceServiceRequest>().SelectMany(r => r.ResourceSpans)
            .SelectMany(r => r.ScopeSpans).SelectMany(s => s.Spans).ToArray();
        spans.Count(s => s.Kind == Span.Types.SpanKind.Server).Should().Be(ratio == "1" ? 101 : 0);
        spans.Count(s => s.Name == "background.work" && s.Events.Count == 1).Should().Be(ratio == "1" ? 25 : 0);
        LogRecord[] logs = posts.Select(p => p.Body).OfType<ExportLogsServiceRequest>().SelectMany(r => r.ResourceLogs)
            .SelectMany(r => r.ScopeLogs).SelectMany(s => s.LogRecords).ToArray();
        LogRecord work = logs.Single(l => l.Body.StringValue == "work.started");
        work.Attributes.Single(a => a.Key == "Attempt").Value.IntValue.Should().Be(42);
        LogRecord failure = logs.Single(l => l.Body.StringValue == "exception.unexpected");
        failure.TraceId.Should().Equal(work.TraceId);
        if (ratio == "1") { spans.Should().ContainSingle(s => s.TraceId == work.TraceId && s.SpanId == work.SpanId); }
        delivery.Snapshot().Should().OnlyContain(s => s.Unknown == 0 && s.Overflow == 0 && s.ReservedBytes == 0);
    }

    private static IEnumerable<Metric> Metrics(OtlpTestReceiver receiver) =>
        receiver.Posts.Select(p => p.Body).OfType<ExportMetricsServiceRequest>()
            .SelectMany(r => r.ResourceMetrics).SelectMany(r => r.ScopeMetrics).SelectMany(s => s.Metrics);

    private static (long Count, long Failed) Totals(OtlpTestReceiver receiver)
    {
        Metric duration = Metrics(receiver).Last(m => m.Name == "http.server.request.duration");
        duration.Unit.Should().Be("s");
        duration.Histogram.AggregationTemporality.Should().Be(AggregationTemporality.Cumulative);
        HistogramDataPoint[] points = duration.Histogram.DataPoints
            .Where(p => p.Attributes.Any(a => a.Key == "http.route" && a.Value.StringValue == "/work/{id:int}")).ToArray();
        points.Should().OnlyContain(p => p.ExplicitBounds.Contains(2d));
        return (points.Sum(p => (long)p.Count), points.Where(p => p.Attributes.Any(
            a => a.Key == "http.response.status_code" && a.Value.IntValue == 500)).Sum(p => (long)p.Count));
    }

    [Theory]
    [InlineData("partial")]
    [InlineData("throttle")]
    public async Task AcknowledgementAndRetryEvidenceCoversActualSdkPayloads(string reply)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using OtlpTestReceiver receiver = await OtlpTestReceiver.StartAsync(token, reply);
        WebApplicationBuilder builder = Builder(receiver, "1");
        builder.AddServiceDefaults();
        await using WebApplication app = builder.Build();
        await app.StartAsync(token);
        TelemetryDelivery delivery = app.Services.GetRequiredService<TelemetryDelivery>();
        using ActivitySource source = new("Fork");
        using Meter meter = new("Fork");
        meter.CreateCounter<long>("fork.work").Add(1);
        source.StartActivity("work")?.Dispose();
        _work(app.Logger, 1, "PRIVATE-KEY", null);
        await delivery.FlushAsync(token);
        delivery.Snapshot().Should().HaveCount(3);
        foreach (SignalDelivery signal in delivery.Snapshot())
        {
            signal.Unknown.Should().Be(0);
            signal.Rejected.Should().Be(reply == "partial" ? 1 : 0);
            signal.Retries.Should().Be(reply == "throttle" ? 1 : 0);
            signal.ReservedBytes.Should().Be(0);
            if (reply == "throttle")
            {
                OtlpTestReceiver.Receipt[] receipts = receiver.Posts.Where(p => p.Path == "/v1/" + signal.Signal).ToArray();
                Stopwatch.GetElapsedTime(receipts[0].Timestamp, receipts[1].Timestamp)
                    .Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(OtlpTestReceiver.Trial.RetryAfterSeconds));
            }
        }
    }

    [Fact]
    public async Task StalledExporterCannotBlockApplicationOrExceedTheSharedShutdownDeadline()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using OtlpTestReceiver receiver = await OtlpTestReceiver.StartAsync(token, "stall");
        WebApplicationBuilder builder = Builder(receiver, "1");
        builder.AddServiceDefaults();
        await using WebApplication app = builder.Build();
        await app.StartAsync(token);
        TelemetryDelivery delivery = app.Services.GetRequiredService<TelemetryDelivery>();
        for (int index = 0; index < 2048; index++) { _work(app.Logger, index, "PRIVATE", null); }
        delivery.Snapshot().Sum(s => s.ReservedBytes).Should().BeLessThanOrEqualTo(8 * 1024 * 1024);
        delivery.Snapshot().Single(s => s.Signal == "logs").Overflow.Should().BePositive();
        Stopwatch clock = Stopwatch.StartNew();
        await app.StopAsync(token);
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(6));
    }
}
