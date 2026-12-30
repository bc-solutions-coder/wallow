using System.Globalization;
using System.Net.Http.Headers;
using Google.Protobuf;
using Google.Rpc;
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Collector.Trace.V1;

namespace Wallow.TelemetryGateway;

/// <summary>Release only OTLP acknowledgement fields and bounded retry guidance to producers.</summary>
internal static class CollectorAcknowledgement
{
    private const string Json = "application/json";
    private const string Protobuf = "application/x-protobuf";
    private const string Warning = "collector warning";

    internal static async Task<IResult> ForwardAsync(HttpContext context, HttpResponseMessage response,
        string signal, string mediaType, GatewayHealth? health, TimeProvider clock, CancellationToken cancellationToken)
    {
        int status = (int)response.StatusCode;
        if (!response.IsSuccessStatusCode)
        {
            if (status is 429 or 502 or 503 or 504 && response.Headers.RetryAfter is RetryConditionHeaderValue retry)
            {
                TimeSpan? delay = retry.Delta ?? retry.Date - clock.GetUtcNow();
                if (delay is { TotalSeconds: >= 0 } value)
                {
                    // Even a clamped delay is longer than the entire five-second producer budget.
                    context.Response.Headers.RetryAfter = Math.Min(86400, Math.Ceiling(value.TotalSeconds))
                        .ToString(CultureInfo.InvariantCulture);
                }
            }

            // Never expose collector Location, auth challenges, cookies or diagnostic bodies.
            return Failure(context, mediaType, signal, status is >= 400 and < 600 ? status : 500);
        }

        if (signal == "faro" || status == StatusCodes.Status204NoContent)
        {
            return Results.StatusCode(status);
        }

        if (status != StatusCodes.Status200OK || response.Content.Headers.ContentEncoding.Count != 0 ||
            !string.Equals(response.Content.Headers.ContentType?.MediaType, mediaType, StringComparison.OrdinalIgnoreCase))
        {
            return Invalid(context, mediaType, signal, health);
        }

        try
        {
            await response.Content.LoadIntoBufferAsync(64 * 1024, cancellationToken).ConfigureAwait(false);
            byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            // Rebuild from a generated response to keep unknown fields and raw messages private.
            (long rejected, bool warning) = Read(signal, mediaType, bytes);
            if (rejected < 0) { return Invalid(context, mediaType, signal, health); }
            health?.RecordAcknowledgement(signal, rejected, warning);
            string message = warning ? Warning : string.Empty;
            bool partial = rejected > 0 || warning;
            IMessage clean = signal switch
            {
                "logs" => new ExportLogsServiceResponse
                {
                    PartialSuccess = partial ? new ExportLogsPartialSuccess { RejectedLogRecords = rejected, ErrorMessage = message } : null,
                },
                "metrics" => new ExportMetricsServiceResponse
                {
                    PartialSuccess = partial ? new ExportMetricsPartialSuccess { RejectedDataPoints = rejected, ErrorMessage = message } : null,
                },
                _ => new ExportTraceServiceResponse
                {
                    PartialSuccess = partial ? new ExportTracePartialSuccess { RejectedSpans = rejected, ErrorMessage = message } : null,
                },
            };
            return Serialize(context, mediaType, status, clean);
        }
        catch (Exception error) when (error is InvalidProtocolBufferException or InvalidJsonException or FormatException or OverflowException
            or HttpRequestException or IOException)
        {
            return Invalid(context, mediaType, signal, health);
        }
    }

    private static (long Rejected, bool Warning) Read(string signal, string mediaType, byte[] bytes)
    {
        MessageParser parser = signal switch
        {
            "logs" => ExportLogsServiceResponse.Parser,
            "metrics" => ExportMetricsServiceResponse.Parser,
            _ => ExportTraceServiceResponse.Parser,
        };
        IMessage ack = mediaType == Protobuf ? parser.ParseFrom(bytes) : parser.ParseJson(System.Text.Encoding.UTF8.GetString(bytes));
        return ack switch
        {
            ExportLogsServiceResponse { PartialSuccess: { } partial } => (partial.RejectedLogRecords, partial.ErrorMessage.Length > 0),
            ExportMetricsServiceResponse { PartialSuccess: { } partial } => (partial.RejectedDataPoints, partial.ErrorMessage.Length > 0),
            ExportTraceServiceResponse { PartialSuccess: { } partial } => (partial.RejectedSpans, partial.ErrorMessage.Length > 0),
            _ => (0, false),
        };
    }

    private static IResult Invalid(HttpContext context, string mediaType, string signal, GatewayHealth? health)
    {
        health?.RecordInvalidAcknowledgement(signal);
        // Retrying a malformed success could duplicate records. HTTP 500 is not an OTLP retry status.
        return Failure(context, mediaType, signal, StatusCodes.Status500InternalServerError);
    }

    internal static IResult Failure(HttpContext context, string mediaType, string signal, int status)
    {
        if (signal == "faro") { return Results.StatusCode(status); }
        Code code = status switch
        {
            401 => Code.Unauthenticated,
            403 => Code.PermissionDenied,
            413 or 429 => Code.ResourceExhausted,
            408 or 504 => Code.DeadlineExceeded,
            502 or 503 => Code.Unavailable,
            < 500 => Code.InvalidArgument,
            _ => Code.Internal,
        };
        return Serialize(context, mediaType, status, new Status { Code = (int)code, Message = "telemetry delivery unconfirmed" });
    }

    private static IResult Serialize(HttpContext context, string mediaType, int status, IMessage message)
    {
        context.Response.StatusCode = status;
        return mediaType == Protobuf
            ? Results.Bytes(message.ToByteArray(), Protobuf)
            : Results.Text(JsonFormatter.Default.Format(message), Json, statusCode: status);
    }
}
