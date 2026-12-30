using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using OpenTelemetry.Trace;

namespace Wallow.ServiceDefaults;

/// <summary>Hosting starts the server activity before middleware. Apply trust to the socket peer at context creation.</summary>
internal sealed class TelemetryContextFactory(IServiceProvider services, TelemetryOptions options) : IHttpContextFactory
{
    private readonly DefaultHttpContextFactory _inner = new(services);
    private readonly TraceIdRatioBasedSampler _roots = new(options.Ratio);

    public HttpContext Create(IFeatureCollection featureCollection)
    {
        HttpContext context = _inner.Create(featureCollection);
        HttpRequest request = context.Request;
        IHeaderDictionary headers = request.Headers;
        headers.Remove("baggage");
        headers.Remove("Correlation-Context");
        headers.Remove("tracestate");
        headers.Remove("Request-Id");
        if (!headers.TryGetValue("traceparent", out Microsoft.Extensions.Primitives.StringValues value)) { return context; }
        if (value.Count != 1 || !ActivityContext.TryParse(value[0], null, isRemote: true, out ActivityContext parent)
            || parent.TraceId == default || parent.SpanId == default)
        {
            headers.Remove("traceparent");
            return context;
        }
        if (context.Connection.RemoteIpAddress is { } remote && options.TrustedProxies.Contains(remote.MapToIPv6())) { return context; }

        // Preserve correlation only for the designated first-party request. Decide sampling locally,
        // using fresh randomness so an untrusted client cannot bias even a fractional sampler.
        if (HttpMethods.IsPost(request.Method) && request.Path.Equals(options.InquiryPath, StringComparison.OrdinalIgnoreCase)
            && headers.Origin.Count == 1 && options.OwnedOrigins.Contains(headers.Origin.ToString()))
        {
            SamplingParameters parameters = new(default, ActivityTraceId.CreateRandom(), "POST /v1/inquiries", ActivityKind.Server);
            string flags = _roots.ShouldSample(parameters).Decision == SamplingDecision.RecordAndSample ? "01" : "00";
            headers["traceparent"] = $"00-{parent.TraceId}-{parent.SpanId}-{flags}";
        }
        else
        {
            headers.Remove("traceparent");
        }
        return context;
    }

    public void Dispose(HttpContext httpContext) => _inner.Dispose(httpContext);
}

/// <summary>SocketsHttpHandler re-evaluates this exact origin allowlist on every redirect.</summary>
internal sealed class OwnedHttpPropagator(TelemetryOptions options) : DistributedContextPropagator
{
    public override IReadOnlyCollection<string> Fields { get; } = ["traceparent", "tracestate", "baggage", "Request-Id", "Correlation-Context"];

    public override void Inject(Activity? activity, object? carrier, PropagatorSetterCallback? setter)
    {
        if (carrier is not HttpRequestMessage request || request.RequestUri is not Uri uri) { return; }
        foreach (string field in Fields) { request.Headers.Remove(field); }
        if (activity?.IdFormat == ActivityIdFormat.W3C && activity.Id is string id && options.OwnedOrigins.Contains(uri.GetLeftPart(UriPartial.Authority)))
        {
            setter?.Invoke(request, "traceparent", id);
        }
    }

    public override void ExtractTraceIdAndState(object? carrier, PropagatorGetterCallback? getter, out string? traceId, out string? traceState)
    {
        traceId = null;
        traceState = null;
    }

    public override IEnumerable<KeyValuePair<string, string?>>? ExtractBaggage(object? carrier, PropagatorGetterCallback? getter) => null;
}
