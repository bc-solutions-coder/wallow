using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Tests.Infrastructure.Services;

public sealed class ApnsPushProviderTests
{
    private const string DeviceToken = "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789";
    private readonly PushMessage _message = PushMessage.Create(TenantId.New(), UserId.New(), "Test Title", "Test Body", TimeProvider.System);

    [Theory]
    [InlineData("production", "api.push.apple.com")]
    [InlineData("sandbox", "api.sandbox.push.apple.com")]
    public async Task AlertUsesConfiguredTopicEnvironmentAndSignedToken(string environment, string host)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using CaptureHandler handler = new();
        using HttpClient http = new(handler);
        ApnsPushProvider provider = CreateProvider(http, key, environment);
        _message.SetClickPath("/inbox?open=1");

        PushDeliveryResult result = await provider.SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);

        result.Success.Should().BeTrue();
        handler.Request!.RequestUri!.AbsoluteUri.Should().Be($"https://{host}/3/device/{DeviceToken}");
        handler.Request.Method.Should().Be(HttpMethod.Post);
        handler.Request.Version.Should().Be(HttpVersion.Version20);
        handler.Request.VersionPolicy.Should().Be(HttpVersionPolicy.RequestVersionExact);
        handler.Request.Headers.GetValues("apns-topic").Should().ContainSingle("org.example.tenant");
        handler.Request.Headers.GetValues("apns-push-type").Should().ContainSingle("alert");
        handler.Request.Content!.Headers.ContentType!.MediaType.Should().Be("application/json");
        using JsonDocument payload = JsonDocument.Parse(handler.Body!);
        JsonElement alert = payload.RootElement.GetProperty("aps").GetProperty("alert");
        alert.GetProperty("title").GetString().Should().Be(_message.Title);
        alert.GetProperty("body").GetString().Should().Be(_message.Body);
        payload.RootElement.GetProperty("clickPath").GetString().Should().Be(_message.ClickPath);
        handler.Request.Headers.Authorization!.Scheme.Should().Be("bearer");
        string[] jwt = handler.Request.Headers.Authorization.Parameter!.Split('.');
        key.VerifyData(Encoding.ASCII.GetBytes($"{jwt[0]}.{jwt[1]}"), Base64Url.DecodeFromChars(jwt[2]),
            HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation).Should().BeTrue();
        using JsonDocument header = JsonDocument.Parse(Base64Url.DecodeFromChars(jwt[0]));
        using JsonDocument claims = JsonDocument.Parse(Base64Url.DecodeFromChars(jwt[1]));
        header.RootElement.GetProperty("alg").GetString().Should().Be("ES256");
        header.RootElement.GetProperty("kid").GetString().Should().Be("AB12345678");
        claims.RootElement.GetProperty("iss").GetString().Should().Be("EXAMPLETEA");
        claims.RootElement.GetProperty("iat").GetInt64().Should().BeInRange(
            DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeSeconds(), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    [Fact]
    public async Task ReusesTokenUntilProviderRejectionOrKeyRotation()
    {
        using ECDsa first = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using ECDsa second = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using CaptureHandler handler = new();
        using HttpClient http = new(handler);

        async Task<string> TokenAsync(ECDsa key)
        {
            await CreateProvider(http, key).SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);
            return handler.Request!.Headers.Authorization!.Parameter!;
        }

        string initial = await TokenAsync(first);
        handler.Response = """{"reason":"ExpiredProviderToken"}""";
        handler.Status = HttpStatusCode.Forbidden;
        (await TokenAsync(first)).Should().Be(initial);
        handler.Status = HttpStatusCode.OK;
        string fresh = await TokenAsync(first);
        fresh.Should().NotBe(initial);
        (await TokenAsync(second)).Should().NotBe(fresh);
    }

    [Fact]
    public void InvalidConfigurationIsRejected()
    {
        using ECDsa valid = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using ECDsa wrong = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        string pem = valid.ExportPkcs8PrivateKeyPem();
        ApnsPushProvider.IsValidConfiguration(Config(pem)).Should().BeTrue();
        ApnsPushProvider.IsValidConfiguration(Config(pem, environment: "dev")).Should().BeFalse();
        ApnsPushProvider.IsValidConfiguration(Config(pem, bundleId: "bad\r\nheader")).Should().BeFalse();
        ApnsPushProvider.IsValidConfiguration(Config(pem, teamId: "invalid")).Should().BeFalse();
        ApnsPushProvider.IsValidConfiguration(Config(pem, keyId: "")).Should().BeFalse();
        ApnsPushProvider.IsValidConfiguration(Config(valid.ExportSubjectPublicKeyInfoPem())).Should().BeFalse();
        ApnsPushProvider.IsValidConfiguration(Config(wrong.ExportPkcs8PrivateKeyPem())).Should().BeFalse();
        ApnsPushProvider.IsValidConfiguration("{}").Should().BeFalse();
    }

    [Fact]
    public async Task InvalidTargetOrPayloadNeverSends()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using CaptureHandler handler = new();
        using HttpClient http = new(handler);
        ApnsPushProvider provider = CreateProvider(http, key);
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        (await provider.SendAsync(_message, "firebase/token", cancellation)).Success.Should().BeFalse();
        (await provider.SendAsync(_message, new string('x', 64), cancellation)).Success.Should().BeFalse();
        _message.SetClickPath("//external.example");
        (await provider.SendAsync(_message, DeviceToken, cancellation)).Success.Should().BeFalse();
        PushMessage large = PushMessage.Create(TenantId.New(), UserId.New(), "title", new string('x', 4096), TimeProvider.System);
        (await provider.SendAsync(large, DeviceToken, cancellation)).Success.Should().BeFalse();
        handler.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData(429, "TooManyRequests")]
    [InlineData(500, "InternalServerError")]
    [InlineData(503, "ServiceUnavailable")]
    [InlineData(503, "Shutdown")]
    public async Task RetriesOnlyCorrelatedTransientRejections(int status, string reason)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using CaptureHandler handler = new() { Status = (HttpStatusCode)status, Response = JsonSerializer.Serialize(new { reason }) };
        using HttpClient http = new(handler);
        PushDeliveryResult result = await CreateProvider(http, key).SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);
        result.Success.Should().BeFalse();
        result.Uncertain.Should().BeFalse();
        result.Retryable.Should().BeTrue();
        result.RetryAfter.Should().Be(TimeSpan.FromSeconds(50));
        result.SubscriptionExpired.Should().BeFalse();
    }

    [Theory]
    [InlineData(429, "TooManyRequests", false, false)]
    [InlineData(503, "ServiceUnavailable", false, true)]
    [InlineData(503, "ServiceUnavailable", true, true)]
    [InlineData(410, "Unregistered", false, false)]
    [InlineData(503, "TooManyRequests", true, false)]
    [InlineData(502, null, true, false)]
    [InlineData(429, null, true, false)]
    public async Task UnverifiedRejectionNeverSchedulesOrDeactivates(int status, string? reason, bool echo, bool extraId)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        long timestamp = DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds();
        using CaptureHandler handler = new()
        {
            Status = (HttpStatusCode)status,
            Response = reason is null ? "<html>private: " + DeviceToken : JsonSerializer.Serialize(new { reason, timestamp }),
            EchoId = echo,
            ExtraId = extraId
        };
        using HttpClient http = new(handler);
        PushDeliveryResult result = await CreateProvider(http, key).SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);
        result.Success.Should().BeFalse();
        result.Uncertain.Should().BeTrue();
        result.Retryable.Should().BeFalse();
        result.SubscriptionExpired.Should().BeFalse();
        result.RetryAfter.Should().BeNull();
        result.ErrorMessage.Should().NotContain(DeviceToken);
        handler.Calls.Should().Be(1);
    }

    [Theory]
    [InlineData("Unregistered", -60, true)]
    [InlineData("Unregistered", -3600, false)]
    [InlineData("Unregistered", 3600, false)]
    [InlineData("BadDeviceToken", -60, false)]
    public async Task OnlyConfirmedUnregistrationAfterRegistrationExpiresTheDevice(string reason, int offset, bool expired)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        long timestamp = DateTimeOffset.UtcNow.AddSeconds(offset).ToUnixTimeMilliseconds();
        using CaptureHandler handler = new() { Status = HttpStatusCode.Gone, Response = JsonSerializer.Serialize(new { reason, timestamp }) };
        using HttpClient http = new(handler);
        PushDeliveryResult result = await CreateProvider(http, key).SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);
        result.Success.Should().BeFalse();
        result.SubscriptionExpired.Should().Be(expired);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("timeout")]
    [InlineData("transport")]
    public async Task UnconfirmedAcceptanceDoesNotReplay(string? error)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using CaptureHandler handler = new() { EchoId = false, Error = error };
        using HttpClient http = new(handler);
        PushDeliveryResult result = await CreateProvider(http, key).SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);
        result.Success.Should().BeFalse();
        result.Uncertain.Should().BeTrue();
        result.Retryable.Should().BeFalse();
        result.ErrorMessage.Should().NotContain(DeviceToken);
        handler.Calls.Should().Be(1);
    }

    private static ApnsPushProvider CreateProvider(HttpClient http, ECDsa key, string environment = "production") =>
        new(http, Config(key.ExportPkcs8PrivateKeyPem(), environment), NullLogger<ApnsPushProvider>.Instance, DateTimeOffset.UtcNow.AddMinutes(-5));

    private static string Config(string privateKey, string environment = "production", string bundleId = "org.example.tenant",
        string teamId = "EXAMPLETEA", string keyId = "AB12345678") =>
        JsonSerializer.Serialize(new { teamId, keyId, bundleId, environment, privateKey });

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Response { get; set; } = string.Empty;
        public string? Error { get; init; }
        public bool ExtraId { get; init; }
        public bool EchoId { get; init; } = true;
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Request = request;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            if (Error == "timeout") { throw new TaskCanceledException(DeviceToken); }
            if (Error == "transport") { throw new HttpRequestException(DeviceToken); }
            HttpResponseMessage response = new(Status) { Content = new StringContent(Response) };
            if (EchoId) { response.Headers.Add("apns-id", request.Headers.GetValues("apns-id")); }
            if (ExtraId) { response.Headers.Add("apns-id", Guid.NewGuid().ToString("D")); }
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(50));
            return response;
        }
    }
}
