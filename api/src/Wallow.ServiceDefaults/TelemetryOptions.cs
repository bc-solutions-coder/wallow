using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using OpenTelemetry.Exporter;

namespace Wallow.ServiceDefaults;

/// <summary>The resolved single destination. The control-plane settings never select an exporter.</summary>
public sealed class TelemetryOptions
{
    private static readonly string[] _signals = ["logs", "traces", "metrics"];
    private const int HeaderBudget = 16 * 1024;
    private readonly Dictionary<string, Uri> _destinations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _headers = new(StringComparer.OrdinalIgnoreCase);

    private TelemetryOptions() { }

    public string Mode { get; private set; } = "disabled";
    public bool Enabled => _destinations.Count > 0;
    public string Service { get; private set; } = "wallow-api";
    public string Namespace { get; private set; } = "wallow";
    public string Environment { get; private set; } = "development";
    public string Release { get; private set; } = "unknown";
    public string Instance { get; } = Guid.NewGuid().ToString("N");
    public double Ratio { get; private set; } = 1;
    public OtlpExportProtocol Protocol { get; private set; } = OtlpExportProtocol.HttpProtobuf;
    public string Summary => FormattableString.Invariant($"Telemetry mode={Mode} protocol={Protocol} service={Service} environment={Environment} release={Release} sampler=parentbased_traceidratio({Ratio}) signals={string.Join(',', _destinations.Keys)}");
    internal string InquiryPath { get; private set; } = "/v1/inquiries";
    internal HashSet<string> OwnedOrigins { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal HashSet<IPAddress> TrustedProxies { get; } = [];
    internal IReadOnlyDictionary<string, string> Headers => _headers;
    internal Uri? Destination(string signal) => _destinations.GetValueOrDefault(signal);

    /// <summary>Strict preflight. All errors are static messages without configuration values.</summary>
    public static TelemetryOptions Resolve(IConfiguration configuration, string environmentName = "development")
    {
        ArgumentNullException.ThrowIfNull(configuration);
        try
        {
            return Parse(configuration, environmentName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or ArgumentException or NotSupportedException)
        {
            throw Invalid("invalid endpoint, resource or header file");
        }
    }

    internal static TelemetryOptions ForHost(IConfiguration configuration, string environmentName)
    {
        try { return Resolve(configuration, environmentName); }
        catch (InvalidOperationException)
        {
            Console.Error.WriteLine("Telemetry disabled: invalid configuration. Check exporter, protocol and server credentials.");
            return new TelemetryOptions();
        }
    }

    private static TelemetryOptions Parse(IConfiguration configuration, string environmentName)
    {
        string? Value(string name) => string.IsNullOrWhiteSpace(configuration[name]) ? null : configuration[name];
        bool Flag(string name)
        {
            if (Value(name) is not string value) { return false; }
            return bool.TryParse(value, out bool enabled) ? enabled : throw Invalid("invalid boolean");
        }
        TelemetryOptions result = new();
        if (Flag("OTEL_SDK_DISABLED")) { return result; }

        string? ratio = Value("OTEL_TRACES_SAMPLER_ARG") ?? Value("OpenTelemetry:TraceSamplingRatio");
        if (ratio is not null)
        {
            if (!double.TryParse(ratio, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                || !double.IsFinite(number) || number is < 0 or > 1) { throw Invalid("invalid sampling ratio"); }
            result.Ratio = number;
        }
        if (Value("OTEL_TRACES_SAMPLER") is not (null or "parentbased_traceidratio"))
        {
            throw Invalid("unsupported sampler");
        }

        string? endpoint = Value("Telemetry:Export:Endpoint");
        string? credential = Value("Telemetry:Export:Credential");
        string? environment = Value("Telemetry:Export:Environment");
        string? release = Value("Telemetry:Export:Release");
        bool registered = endpoint is not null || credential is not null || environment is not null || release is not null;
        bool direct = configuration.GetChildren().Any(section => section.Key.StartsWith("OTEL_EXPORTER_OTLP_", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(section.Value)) || Value("WALLOW_OTLP_HEADERS_FILE") is not null
            || _signals.Any(s => Value($"OTEL_{s.ToUpperInvariant()}_EXPORTER") is not (null or "none"));
        if (registered && direct) { throw Invalid("conflicting destinations"); }
        if (!registered && !direct) { return result; }
        bool allowHttp = Flag("WALLOW_OTLP_ALLOW_HTTP");
        if (registered)
        {
            if (endpoint is null || credential is null || environment is not ("development" or "staging" or "production" or "test")
                || release is null || !TelemetryPrivacy.IsLabel(release) || credential.Length > 512
                || credential.Split('.') is not [string id, string secret] || id.Length == 0 || secret.Length == 0
                || !credential.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            {
                throw Invalid("incomplete or invalid registration");
            }
            result.Mode = "registered";
            result._headers.Add("Authorization", $"Bearer {credential}");
            result._headers.Add("X-Wallow-Environment", environment);
            result._headers.Add("X-Wallow-Release", release);
        }
        else
        {
            endpoint = Value("OTEL_EXPORTER_OTLP_ENDPOINT");
            result.Mode = Value("ASPIRE_RESOURCE_SERVICE_ENDPOINT_URL") is not null ? "aspire" : "direct";
            result.Protocol = Value("OTEL_EXPORTER_OTLP_PROTOCOL") switch
            {
                null or "http/protobuf" => OtlpExportProtocol.HttpProtobuf,
                "grpc" => OtlpExportProtocol.Grpc,
                _ => throw Invalid("unsupported protocol"),
            };
            result.ReadHeaders(Value("WALLOW_OTLP_HEADERS_FILE"), Value("OTEL_EXPORTER_OTLP_HEADERS"));
        }

        Dictionary<string, string> resource = Pairs(Value("OTEL_RESOURCE_ATTRIBUTES"));
        result.Service = Label(Value("OTEL_SERVICE_NAME") ?? "wallow-api");
        result.Namespace = Label(resource.GetValueOrDefault("service.namespace") ?? "wallow");
        result.Environment = Label(environment ?? resource.GetValueOrDefault("deployment.environment.name") ?? environmentName.ToLowerInvariant());
        result.Release = Label(release ?? resource.GetValueOrDefault("service.version") ?? "unknown");
        result.InquiryPath = (Value("PathBase")?.TrimEnd('/') ?? "") + "/v1/inquiries";
        foreach (string origin in Split(Value("WALLOW_OTLP_OWNED_ORIGINS")))
        {
            Uri uri = Address(origin, allowHttp);
            if (uri.AbsolutePath != "/") { throw Invalid("expected an origin"); }
            result.OwnedOrigins.Add(uri.GetLeftPart(UriPartial.Authority));
        }
        foreach (string proxy in Split(Value("WALLOW_OTLP_TRUSTED_PROXIES")))
        {
            if (!IPAddress.TryParse(proxy, out IPAddress? address)) { throw Invalid("expected a trusted IP address"); }
            result.TrustedProxies.Add(address.MapToIPv6());
        }

        Uri? destination = endpoint is null ? null : Address(endpoint, allowHttp);
        bool grpc = result.Protocol == OtlpExportProtocol.Grpc;
        if (destination is not null && _signals.Any(s => destination.AbsolutePath.TrimEnd('/').EndsWith($"/v1/{s}", StringComparison.Ordinal)))
        {
            throw Invalid("expected an OTLP base endpoint");
        }
        string? resolvedBase = destination?.AbsoluteUri.TrimEnd('/');
        foreach (string signal in _signals)
        {
            string key = signal.ToUpperInvariant();
            string prefix = $"OTEL_EXPORTER_OTLP_{key}_";
            string? exporter = Value($"OTEL_{key}_EXPORTER");
            string? specific = Value(prefix + "ENDPOINT");
            if (Value(prefix + "HEADERS") is not null || Value(prefix + "PROTOCOL") is string protocol && protocol != (grpc ? "grpc" : "http/protobuf"))
            {
                throw Invalid("conflicting signal settings");
            }
            if (exporter == "none" && !registered && specific is null) { continue; }
            if (exporter is not (null or "otlp")) { throw Invalid("unsupported signal selection"); }
            string suffix = grpc ? "" : $"/v1/{signal}";
            if (specific is not null)
            {
                string address = Address(specific, allowHttp).AbsoluteUri.TrimEnd('/');
                if (!address.EndsWith(suffix, StringComparison.Ordinal)) { throw Invalid("invalid signal endpoint"); }
                string candidate = address[..^suffix.Length];
                resolvedBase ??= candidate;
                if (candidate != resolvedBase) { throw Invalid("multiple destinations"); }
            }
            if (resolvedBase is null || (destination is null && specific is null)) { throw Invalid("missing OTLP endpoint"); }
            result._destinations.Add(signal, new Uri(resolvedBase + suffix));
        }
        if (!result.Enabled) { result.Mode = "disabled"; }
        return result;
    }

    private static string Label(string value) => TelemetryPrivacy.IsLabel(value) ? value : throw Invalid("invalid resource label");

    private static Uri Address(string value, bool allowHttp)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) || uri.Scheme is not ("http" or "https")
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0
            || value.Any(char.IsWhiteSpace) || (uri.Scheme == "http" && !uri.IsLoopback && !allowHttp))
        {
            throw Invalid("invalid or insecure endpoint");
        }
        return uri;
    }

    private static string[] Split(string? value) => value?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    private static Dictionary<string, string> Pairs(string? value)
    {
        Dictionary<string, string> entries = new(StringComparer.OrdinalIgnoreCase);
        foreach (string pair in Split(value))
        {
            if (pair.Split('=', 2) is not [string key, string field] || !entries.TryAdd(key, Uri.UnescapeDataString(field)))
            {
                throw Invalid("invalid key-value pair");
            }
        }
        return entries;
    }

    private void ReadHeaders(string? file, string? inline)
    {
        if (file is null)
        {
            if (inline?.Length > HeaderBudget) { throw Invalid("oversized headers"); }
            foreach ((string key, string value) in Pairs(inline)) { AddHeader(key, value); }
            return;
        }
        if (inline is not null) { throw Invalid("conflicting headers"); }
        using FileStream stream = File.OpenRead(file);
        byte[] bytes = new byte[HeaderBudget + 1];
        int length = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (length > HeaderBudget) { throw Invalid("oversized header file"); }
        using JsonDocument document = JsonDocument.Parse(bytes.AsMemory(0, length));
        if (document.RootElement.ValueKind != JsonValueKind.Object) { throw Invalid("expected a header map"); }
        foreach (JsonProperty item in document.RootElement.EnumerateObject())
        {
            if (item.Value.ValueKind != JsonValueKind.String) { throw Invalid("expected a header value"); }
            AddHeader(item.Name, item.Value.GetString()!);
        }
    }

    private void AddHeader(string key, string value)
    {
        if (key.Length is 0 or > 128 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            || key.ToLowerInvariant() is "host" or "connection" or "content-length" or "content-encoding" or "content-type"
                or "transfer-encoding" or "cookie" or "proxy-authorization" or "traceparent" or "tracestate" or "baggage"
            || string.IsNullOrWhiteSpace(value) || value.Any(c => c is < ' ' or > '~') || !_headers.TryAdd(key, value))
        {
            throw Invalid("invalid or duplicate header");
        }
    }

    private static InvalidOperationException Invalid(string reason) => new($"Invalid telemetry configuration: {reason}.");
}
