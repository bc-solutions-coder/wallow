using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using Google.Protobuf;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Collector.Trace.V1;

namespace Wallow.Api.Tests;

/// <summary>Loopback OTLP recorder. Never retain raw headers or credentials.</summary>
internal sealed class OtlpTestReceiver : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<Receipt> _received = new();
    private readonly TaskCompletionSource _metrics = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentDictionary<string, byte> _throttled = new();
    private readonly Channel<string> _aborted = Channel.CreateUnbounded<string>();
    private readonly string _reply;

    private OtlpTestReceiver(string reply)
    {
        _reply = reply;
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _app = builder.Build();
        _app.MapPost("/v1/{signal}", ReceiveAsync);
    }

    internal static TrialCases Trial { get; } = JsonSerializer.Deserialize<TrialCases>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "observability", "cases.json")), JsonSerializerOptions.Web)!;

    internal Uri Endpoint => new(_app.Urls.Single());

    internal Receipt[] Posts => _received.ToArray();

    internal Task<string> NextDisconnectAsync(CancellationToken cancellationToken)
        => _aborted.Reader.ReadAsync(cancellationToken).AsTask().WaitAsync(TimeSpan.FromMilliseconds(Trial.TimeoutMs), cancellationToken);

    internal Task MetricReceived => _metrics.Task;

    internal static async Task<OtlpTestReceiver> StartAsync(CancellationToken cancellationToken, string reply = "ok")
    {
        OtlpTestReceiver receiver = new(reply);
        await receiver._app.StartAsync(cancellationToken);
        return receiver;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private async Task ReceiveAsync(HttpContext context)
    {
        HttpRequest request = context.Request;
        string signal = (string)request.RouteValues["signal"]!;
        using MemoryStream stream = new();
        await request.Body.CopyToAsync(stream, context.RequestAborted);
        byte[] payload = stream.ToArray();
        bool json = request.HasJsonContentType();
        object body = json ? JsonSerializer.Deserialize<JsonElement>(payload) : signal switch
        {
            "traces" => ExportTraceServiceRequest.Parser.ParseFrom(payload),
            "metrics" => ExportMetricsServiceRequest.Parser.ParseFrom(payload),
            "logs" => ExportLogsServiceRequest.Parser.ParseFrom(payload),
            _ => throw new InvalidDataException(signal),
        };
        _received.Enqueue(new(request.Path, request.ContentType, request.Headers.ContentEncoding.ToString(),
            request.Headers["X-Trial-Instance"].ToString(), request.Headers.Authorization == "Bearer test.credential",
            payload.Length, Stopwatch.GetTimestamp(), body));
        if (signal == "metrics") { _metrics.TrySetResult(); }
        if (_reply == "stall")
        {
            try
            {
                await Task.Delay(Timeout.Infinite, context.RequestAborted);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                _aborted.Writer.TryWrite(signal);
            }
            return;
        }

        if (_reply == "throttle" && _throttled.TryAdd(signal, 0))
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = Trial.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
            return;
        }

        bool partial = _reply == "partial";
        if (json)
        {
            await context.Response.WriteAsJsonAsync<object>(partial ? Trial.Partial.GetProperty(signal) : new { }, context.RequestAborted);
            return;
        }

        context.Response.ContentType = "application/x-protobuf";
        if (partial)
        {
            string result = Trial.Partial.GetProperty(signal).GetRawText();
            IMessage response = signal switch
            {
                "traces" => ExportTraceServiceResponse.Parser.ParseJson(result),
                "logs" => ExportLogsServiceResponse.Parser.ParseJson(result),
                "metrics" => ExportMetricsServiceResponse.Parser.ParseJson(result),
                _ => throw new InvalidDataException(signal),
            };
            await context.Response.Body.WriteAsync(response.ToByteArray(), context.RequestAborted);
        }
    }

    internal sealed record Receipt(string Path, string? ContentType, string Encoding, string Instance,
        bool HasTestCredential, int Bytes, long Timestamp, object Body);

    internal sealed record TrialCases(string Service, string[] Instances, string Scope, int Requests, double DurationSeconds,
        string Job, string Parent, int Attempt, int TimeoutMs, int GatewayBytes, int OversizedRecords, JsonElement Partial, int RetryAfterSeconds);
}
