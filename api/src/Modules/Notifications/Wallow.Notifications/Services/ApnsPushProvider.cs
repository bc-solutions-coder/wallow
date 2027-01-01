using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Infrastructure.Services;

public sealed partial class ApnsPushProvider(
    HttpClient http,
    string credentials,
    ILogger<ApnsPushProvider> logger,
    DateTimeOffset? registeredAt = null) : IPushProvider
{
    private static readonly JsonSerializerOptions _json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
    };

    private static readonly MemoryCache _tokens = new(new MemoryCacheOptions { SizeLimit = 1024 });
    private static readonly Lock _tokenLock = new();

    public static bool IsValidConfiguration(string credentials)
    {
        using ECDsa signer = ECDsa.Create();
        return LoadCredentials(credentials, signer) is not null;
    }

    public async Task<PushDeliveryResult> SendAsync(PushMessage message, string deviceToken, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!NativePushToken.IsApple(deviceToken)
            || !PushContent.IsLocalClickPath(message.ClickPath)
            || !PushContent.IsValidText(message.Title) || !PushContent.IsValidText(message.Body))
        {
            return new(false, "APNs device token or message is invalid.");
        }

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            aps = new { alert = new { title = message.Title, body = message.Body } },
            clickPath = message.ClickPath,
        });
        if (payload.Length > 4096) { return new(false, "APNs payload exceeds the 4096-byte limit."); }

        using ECDsa signer = ECDsa.Create();
        Credentials? config = LoadCredentials(credentials, signer);
        if (config is null) { return new(false, "APNs signing configuration is invalid."); }

        string host = config.Environment == "sandbox" ? "api.sandbox.push.apple.com" : "api.push.apple.com";
        using HttpRequestMessage request = new(HttpMethod.Post, new Uri($"https://{host}/3/device/{deviceToken}"))
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = new ByteArrayContent(payload),
        };
        Guid id = Guid.NewGuid();
        TokenKey key = new(message.TenantId, config.TeamId, config.KeyId, config.BundleId, config.Environment,
            Convert.ToHexString(SHA256.HashData(signer.ExportSubjectPublicKeyInfo())));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Authorization = new AuthenticationHeaderValue("bearer", GetToken(key, signer));
        request.Headers.Add("apns-topic", config.BundleId);
        request.Headers.Add("apns-push-type", "alert");
        request.Headers.Add("apns-id", id.ToString("D"));

        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
            bool confirmed = response.Headers.TryGetValues("apns-id", out IEnumerable<string>? values)
                && values.ToArray() is [string value] && Guid.TryParseExact(value, "D", out Guid echoed) && echoed == id;
            if (response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.OK && confirmed) { return new(true, null); }
                return new(false, "APNs acceptance was not confirmed.", Uncertain: true);
            }

            Rejection? rejection = confirmed ? await ReadRejectionAsync(response.Content, cancellationToken) : null;
            if (string.IsNullOrWhiteSpace(rejection?.Reason))
            {
                return new(false, "APNs acceptance was not confirmed.", Uncertain: true);
            }

            if (response.StatusCode == HttpStatusCode.Forbidden) { _tokens.Remove(key); }
            int status = (int)response.StatusCode;
            bool retry = (status, rejection.Reason) is (429, "TooManyRequests") or (500, "InternalServerError")
                or (503, "ServiceUnavailable" or "Shutdown");
            if ((status == 429 || status >= 500) && !retry)
            {
                return new(false, "APNs rejection was not confirmed.", Uncertain: true);
            }
            LogRejected(logger, status);
            bool expired = status == 410 && registeredAt is { } registration
                && rejection is { Reason: "Unregistered", Timestamp: long timestamp }
                && timestamp >= registration.ToUnixTimeMilliseconds() && timestamp <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return new(false, $"APNs returned HTTP {status}.", expired, retry, retry ? PushRetryAfter.Read(response.Headers.RetryAfter) : null);
        }
        catch (Exception exception) when (exception is OperationCanceledException or HttpRequestException or IOException)
        {
            return new(false, "APNs acceptance was not confirmed.", Uncertain: true);
        }
    }

    private static async Task<Rejection?> ReadRejectionAsync(HttpContent content, CancellationToken cancellationToken)
    {
        try
        {
            return JsonSerializer.Deserialize<Rejection>(await content.ReadAsByteArrayAsync(cancellationToken), _json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Credentials? LoadCredentials(string json, ECDsa signer)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > 4096) { return null; }
        try
        {
            Credentials? config = JsonSerializer.Deserialize<Credentials>(json, _json);
            if (config is null || !IsAppleIdentifier(config.TeamId) || !IsAppleIdentifier(config.KeyId)
                || config.Environment is not ("production" or "sandbox")
                || config.BundleId.Length is 0 or > 255 || !config.BundleId.Contains('.', StringComparison.Ordinal)
                || config.BundleId.Split('.').Any(part => part.Length == 0 || !part.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
                || !PemEncoding.TryFind(config.PrivateKey, out PemFields pem)
                || config.PrivateKey[pem.Label] != "PRIVATE KEY" || config.PrivateKey[pem.Location] != config.PrivateKey.Trim())
            {
                return null;
            }
            signer.ImportFromPem(config.PrivateKey);
            return signer.ExportParameters(false).Curve.Oid.Value == ECCurve.NamedCurves.nistP256.Oid.Value ? config : null;
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or CryptographicException or FormatException)
        {
            return null;
        }
    }

    private static bool IsAppleIdentifier(string value) =>
        value.Length == 10 && value.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c));

    // APNs tokens may be used for one hour. Reuse across sends for the same
    // tenant, environment, topic and signing key without retaining the PEM.
    private static string GetToken(TokenKey key, ECDsa signer)
    {
        lock (_tokenLock)
        {
            if (_tokens.TryGetValue(key, out string? cached) && cached is not null) { return cached; }
            string header = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new { alg = "ES256", kid = key.KeyId }));
            string claims = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new { iss = key.TeamId, iat = DateTimeOffset.UtcNow.ToUnixTimeSeconds() }));
            string unsigned = $"{header}.{claims}";
            byte[] signature = signer.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            string token = $"{unsigned}.{Base64Url.EncodeToString(signature)}";
            _tokens.Set(key, token, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(45) });
            return token;
        }
    }

    private sealed class Credentials
    {
        public required string TeamId { get; init; }
        public required string KeyId { get; init; }
        public required string BundleId { get; init; }
        public required string Environment { get; init; }
        public required string PrivateKey { get; init; }
    }

    private sealed record TokenKey(TenantId TenantId, string TeamId, string KeyId, string BundleId, string Environment, string PublicKeyFingerprint);
    private sealed record Rejection(string Reason, long? Timestamp);

    [LoggerMessage(Level = LogLevel.Warning, Message = "APNs rejected a push request with HTTP {Status}.")]
    private static partial void LogRejected(ILogger logger, int status);
}
