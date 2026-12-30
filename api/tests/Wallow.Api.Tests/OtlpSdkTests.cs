using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Collector.Trace.V1;
using OpenTelemetry.Proto.Trace.V1;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using static Wallow.Api.Tests.OtlpTestReceiver;

namespace Wallow.Api.Tests;

public sealed class OtlpSdkTests
{
    private static readonly Action<ILogger, int, Exception?> _started = LoggerMessage.Define<int>(
        LogLevel.Information, new EventId(1, "work.started"), "Attempt {Attempt}");

    private static readonly Action<ILogger, string, Exception?> _payload = LoggerMessage.Define<string>(
        LogLevel.Information, new EventId(2, "work.payload"), "Work {Payload}");

    [Fact]
    public async Task Sdk_ShutdownDrainsAllSignals_WithTypedFieldsAndSeparateJob()
    {
        await using OtlpTestReceiver receiver = await StartAsync(TestContext.Current.CancellationToken);
        string instance = Trial.Instances[0];
        using ActivitySource source = new(Trial.Scope);
        using Meter meter = new(Trial.Scope);
        using TracerProvider traces = Traces(receiver, instance);
        using MeterProvider metrics = Sdk.CreateMeterProviderBuilder()
            .SetResourceBuilder(Resource(instance))
            .AddMeter(Trial.Scope)
            .AddOtlpExporter(options => Configure(options, receiver, instance, "metrics"))
            .Build();
        using (ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddOpenTelemetry(options =>
        {
            options.SetResourceBuilder(Resource(instance));
            options.AddOtlpExporter(export => Configure(export, receiver, instance, "logs"));
        })))
        {
            ActivityContext.TryParse(Trial.Parent, null, isRemote: true, out ActivityContext parent).Should().BeTrue();
            using (Activity? unsampled = source.StartActivity("trusted", ActivityKind.Server, parent))
            {
                unsampled!.Recorded.Should().BeFalse();
                unsampled.TraceId.Should().Be(parent.TraceId);
            }

            Histogram<double> duration = meter.CreateHistogram<double>("http.server.request.duration", "s");
            for (int index = 0; index < Trial.Requests; index++)
            {
                using Activity? request = source.StartActivity("GET /work", ActivityKind.Server);
                duration.Record(Trial.DurationSeconds);
                if (index == 0) { _started(factory.CreateLogger(Trial.Scope), Trial.Attempt, null); }
            }

            source.StartActivity(Trial.Job)?.Dispose();
        }

        traces.Shutdown(Trial.TimeoutMs).Should().BeTrue();
        metrics.Shutdown(Trial.TimeoutMs).Should().BeTrue();
        Receipt[] posts = receiver.Posts;
        posts.Select(post => post.Path).Should().BeEquivalentTo("/v1/logs", "/v1/traces", "/v1/metrics");
        foreach (Receipt post in posts)
        {
            post.ContentType.Should().Be("application/x-protobuf");
            post.Encoding.Should().BeEmpty();
            post.Instance.Should().Be(instance);
            post.Bytes.Should().BeInRange(1, Trial.GatewayBytes);
        }

        ResourceSpans resource = posts.Select(p => p.Body).OfType<ExportTraceServiceRequest>().Single().ResourceSpans.Single();
        resource.Resource.Attributes.Single(a => a.Key == "service.instance.id").Value.StringValue.Should().Be(instance);
        ScopeSpans scope = resource.ScopeSpans.Single();
        scope.Scope.Name.Should().Be(Trial.Scope);
        scope.Spans.Should().HaveCount(Trial.Requests + 1);
        scope.Spans.Count(span => span.Kind == Span.Types.SpanKind.Server).Should().Be(Trial.Requests);
        scope.Spans.Single(span => span.Name == Trial.Job).Kind.Should().Be(Span.Types.SpanKind.Internal);
        scope.Spans.Should().OnlyContain(span => span.StartTimeUnixNano > 0 && span.EndTimeUnixNano >= span.StartTimeUnixNano);

        OpenTelemetry.Proto.Metrics.V1.Metric metric = posts.Select(p => p.Body).OfType<ExportMetricsServiceRequest>().Single()
            .ResourceMetrics.Single().ScopeMetrics.Single().Metrics.Single();
        metric.Name.Should().Be("http.server.request.duration");
        metric.Unit.Should().Be("s");
        metric.Histogram.DataPoints.Single().Count.Should().Be((ulong)Trial.Requests);
        OpenTelemetry.Proto.Logs.V1.LogRecord log = posts.Select(p => p.Body).OfType<ExportLogsServiceRequest>().Single()
            .ResourceLogs.Single().ScopeLogs.Single().LogRecords.Single();
        log.Attributes.Single(a => a.Key == "Attempt").Value.IntValue.Should().Be(Trial.Attempt);
        scope.Spans.Should().ContainSingle(span => span.TraceId == log.TraceId && span.SpanId == log.SpanId);
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("partial")]
    [InlineData("throttle")]
    [InlineData("stall")]
    public async Task Exporter_CharacterizesGatewayLimitsAndResponseHandling(string reply)
    {
        await using OtlpTestReceiver receiver = await StartAsync(TestContext.Current.CancellationToken, reply);
        string instance = Trial.Instances[1];
        using ActivitySource source = new(Trial.Scope);
        using TracerProvider provider = Traces(receiver, instance, reply == "stall" ? 500 : Trial.TimeoutMs);
        if (reply == "ok")
        {
            WriteLargeSpans(source);
        }
        else
        {
            source.StartActivity("work")?.Dispose();
        }

        // ForceFlush reports queue completion, not collector acceptance.
        provider.ForceFlush(Trial.TimeoutMs).Should().BeTrue();
        Receipt post = receiver.Posts.Should().ContainSingle().Which;
        post.Instance.Should().Be(instance);
        if (reply == "ok") { post.Bytes.Should().BeGreaterThan(Trial.GatewayBytes); }
        if (reply == "stall")
        {
            (await receiver.NextDisconnectAsync(TestContext.Current.CancellationToken)).Should().Be("traces");
        }
    }

    [Theory]
    [InlineData(512, 0)]
    [InlineData(64, 3)]
    public async Task Exporter_EnforcesByteCeiling_ButDropsWholeOversizedTraceBatch(int batchSize, int expectedPosts)
    {
        await using OtlpTestReceiver receiver = await StartAsync(TestContext.Current.CancellationToken);
        using ActivitySource source = new(Trial.Scope);
        using TracerProvider provider = Sdk.CreateTracerProviderBuilder()
            .AddSource(Trial.Scope)
            .SetSampler(new AlwaysOnSampler())
            .AddOtlpExporter(options =>
            {
                Configure(options, receiver, Trial.Instances[0], "traces");
                options.MaxRequestSizeBytes = Trial.GatewayBytes;
                options.BatchExportProcessorOptions.MaxExportBatchSize = batchSize;
            })
            .Build();
        WriteLargeSpans(source);
        provider.Shutdown(Trial.TimeoutMs).Should().BeTrue();
        Receipt[] posts = receiver.Posts;
        posts.Should().HaveCount(expectedPosts);
        if (expectedPosts > 0)
        {
            posts.Should().OnlyContain(post => post.Bytes <= Trial.GatewayBytes);
            posts.Select(post => (ExportTraceServiceRequest)post.Body)
                .SelectMany(body => body.ResourceSpans).SelectMany(resource => resource.ScopeSpans)
                .Sum(scope => scope.Spans.Count).Should().Be(Trial.OversizedRecords);
        }
    }

    [Theory]
    [InlineData("partial")]
    [InlineData("throttle")]
    [InlineData("stall")]
    [InlineData("default-size")]
    [InlineData("byte-limit")]
    [InlineData("smaller-batches")]
    public async Task LogAndMetricShutdown_CharacterizesResponseAndByteLimits(string scenario)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        bool large = scenario is "default-size" or "byte-limit" or "smaller-batches";
        await using OtlpTestReceiver receiver = await StartAsync(token, large ? "ok" : scenario);
        void Options(OtlpExporterOptions options, string signal)
        {
            Configure(options, receiver, Trial.Instances[1], signal, scenario == "stall" ? 500 : Trial.TimeoutMs);
            if (scenario is "byte-limit" or "smaller-batches")
            {
                options.MaxRequestSizeBytes = Trial.GatewayBytes;
            }
        }

        using Meter meter = new(Trial.Scope);
        using MeterProvider metrics = Sdk.CreateMeterProviderBuilder()
            .AddMeter(Trial.Scope)
            .AddOtlpExporter(options => Options(options, "metrics"))
            .Build();
        Counter<int> counter = meter.CreateCounter<int>("work");
        using (ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddOpenTelemetry(options =>
            options.AddOtlpExporter((export, processor) =>
            {
                Options(export, "logs");
                if (scenario == "smaller-batches")
                {
                    processor.BatchExportProcessorOptions.MaxExportBatchSize = 64;
                }
            }))))
        {
            ILogger logger = factory.CreateLogger(Trial.Scope);
            string payload = large ? new string('x', 8192) : "work";
            for (int index = 0; index < (large ? Trial.OversizedRecords : 1); index++)
            {
                _payload(logger, payload, null);
                counter.Add(1, new("index", index), new("payload", payload));
            }
        }
        metrics.Shutdown(Trial.TimeoutMs).Should().BeTrue();
        if (scenario == "stall")
        {
            string[] aborted = [await receiver.NextDisconnectAsync(token), await receiver.NextDisconnectAsync(token)];
            aborted.Should().BeEquivalentTo("logs", "metrics");
        }

        Receipt[] posts = receiver.Posts;
        if (scenario is "byte-limit" or "smaller-batches")
        {
            posts.Should().OnlyContain(p => p.Bytes <= Trial.GatewayBytes);
            ExportMetricsServiceRequest[] batches = posts.Select(p => p.Body).OfType<ExportMetricsServiceRequest>().ToArray();
            batches.Length.Should().BeGreaterThan(1);
            batches.SelectMany(b => b.ResourceMetrics).SelectMany(r => r.ScopeMetrics).SelectMany(s => s.Metrics)
                .Sum(m => m.Sum.DataPoints.Count).Should().Be(Trial.OversizedRecords);
            ExportLogsServiceRequest[] logs = posts.Select(p => p.Body).OfType<ExportLogsServiceRequest>().ToArray();
            logs.Should().HaveCount(scenario == "byte-limit" ? 0 : 3);
            logs.SelectMany(b => b.ResourceLogs).SelectMany(r => r.ScopeLogs).Sum(s => s.LogRecords.Count)
                .Should().Be(scenario == "byte-limit" ? 0 : Trial.OversizedRecords);
            return;
        }

        posts.Select(p => p.Path).Should().BeEquivalentTo("/v1/logs", "/v1/metrics");
        if (large) { posts.Should().OnlyContain(p => p.Bytes > Trial.GatewayBytes); }
    }

    private static void WriteLargeSpans(ActivitySource source)
    {
        string value = new('x', 1024);
        for (int index = 0; index < Trial.OversizedRecords; index++)
        {
            using Activity? span = source.StartActivity("large");
            for (int key = 0; key < 8; key++) { span!.SetTag($"key{key}", value); }
        }
    }

    private static ResourceBuilder Resource(string instance)
        => ResourceBuilder.CreateEmpty().AddService(Trial.Service, serviceInstanceId: instance);

    private static TracerProvider Traces(OtlpTestReceiver receiver, string instance, int? timeout = null)
        => Sdk.CreateTracerProviderBuilder()
            .SetResourceBuilder(Resource(instance))
            .AddSource(Trial.Scope)
            .SetSampler(new ParentBasedSampler(new AlwaysOnSampler()))
            .AddOtlpExporter(options => Configure(options, receiver, instance, "traces", timeout))
            .Build();

    private static void Configure(OtlpExporterOptions options, OtlpTestReceiver receiver, string instance, string signal, int? timeout = null)
    {
        options.Protocol = OtlpExportProtocol.HttpProtobuf;
        options.Endpoint = new Uri(receiver.Endpoint, "/v1/" + signal);
        options.Headers = "x-trial-instance=" + instance;
        options.TimeoutMilliseconds = timeout ?? Trial.TimeoutMs;
    }
}
