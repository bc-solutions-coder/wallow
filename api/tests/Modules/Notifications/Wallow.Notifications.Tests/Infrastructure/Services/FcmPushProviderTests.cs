using System.Net;
using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Tests.Infrastructure.Services;

public class FcmPushProviderTests
{
    private const string DeviceToken = "fcm-device-token-123";
    private const string Credential = "test-bearer-credential";

    private readonly PushMessage _message = PushMessage.Create(
        TenantId.New(),
        UserId.New(),
        "Test Title",
        "Test Body",
        TimeProvider.System);

#pragma warning disable CA2000 // Test logger factory is not disposed.
    private static ILogger<FcmPushProvider> CreateLogger()
    {
        return LoggerFactory.Create(b => b.AddSimpleConsole().SetMinimumLevel(LogLevel.Trace))
            .CreateLogger<FcmPushProvider>();
    }
#pragma warning restore CA2000

#pragma warning disable CA2000 // The helper retains the client through the provider; neither disposes it.
    private static FcmPushProvider CreateProvider(HttpMessageHandler handler, string credential = Credential)
    {
        HttpClient httpClient = new(handler);
        return new FcmPushProvider(httpClient, credential, CreateLogger());
    }
#pragma warning restore CA2000

    [Theory]
    [InlineData("1234567890ABCDEF1234567890abcdef1234567890ABCDEF1234567890abcdef")]
    [InlineData("first,second")]
    [InlineData("first second")]
    [InlineData("first;second")]
    [InlineData("first:second:third")]
    [InlineData("/topics/broadcast")]
    [InlineData("#all")]
    [InlineData("https://push.example.com/sub")]
    [InlineData("token\n")]
    [InlineData("")]
    public async Task InvalidTargetDoesNotReachFirebase(string token)
    {
        using MockHttpMessageHandler handler = new(HttpStatusCode.OK);
        using HttpClient http = new(handler);
        FcmPushProvider provider = new(http, Credential, new CaptureLogger());

        PushDeliveryResult result = await provider.SendAsync(_message, token, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.Retryable.Should().BeFalse();
        result.Uncertain.Should().BeFalse();
        handler.LastRequest.Should().BeNull();
    }

    [Theory]
    [InlineData(200, "")]
    [InlineData(200, "<html>response</html>")]
    [InlineData(200, "{}")]
    [InlineData(200, "{\"name\":\"projects/-/messages/1\"}")]
    [InlineData(200, "{\"name\":\"projects/project/messages/1\",\"name\":\"projects/other/messages/1\"}")]
    [InlineData(204, "{\"name\":\"projects/project/messages/1\"}")]
    public async Task IncompleteReceiptIsUncertain(int status, string response)
    {
        using MockHttpMessageHandler handler = new((HttpStatusCode)status, response);
        PushDeliveryResult result = await CreateProvider(handler).SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);
        result.Success.Should().BeFalse();
        result.Uncertain.Should().BeTrue();
        result.SubscriptionExpired.Should().BeFalse();
        result.Retryable.Should().BeFalse();
    }

    [Theory]
    [InlineData(DeviceToken)]
    [InlineData("testRegistration:valid_suffix-123")]
    public async Task SendAsync_WhenSuccessful_ReturnsSuccessResult(string token)
    {
        using MockHttpMessageHandler handler = new(HttpStatusCode.OK, """{"name":"projects/example/messages/0:1234%abcd"}""");
        FcmPushProvider provider = CreateProvider(handler);

        PushDeliveryResult result = await provider.SendAsync(_message, token, TestContext.Current.CancellationToken);

        result.Success.Should().BeTrue();
        result.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_WhenSuccessful_SendsToFcmEndpoint()
    {
        using MockHttpMessageHandler handler = new(HttpStatusCode.OK);
        FcmPushProvider provider = CreateProvider(handler);

        await provider.SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);

        handler.LastRequest.Should().NotBeNull();
        handler.LastRequest!.RequestUri!.ToString().Should().Be("https://fcm.googleapis.com/v1/projects/-/messages:send");
        handler.LastRequest.Method.Should().Be(HttpMethod.Post);
    }

    [Fact]
    public async Task SendAsync_WhenSuccessful_SetsBearerAuthorizationHeader()
    {
        using MockHttpMessageHandler handler = new(HttpStatusCode.OK);
        FcmPushProvider provider = CreateProvider(handler);

        await provider.SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);

        handler.LastRequest!.Headers.Authorization.Should().NotBeNull();
        handler.LastRequest.Headers.Authorization!.Scheme.Should().Be("Bearer");
        handler.LastRequest.Headers.Authorization.Parameter.Should().Be(Credential);
    }

    [Fact]
    public async Task SendAsync_WhenSuccessful_SendsJsonPayloadWithTokenAndNotification()
    {
        using MockHttpMessageHandler handler = new(HttpStatusCode.OK);
        FcmPushProvider provider = CreateProvider(handler);

        await provider.SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);

        handler.LastRequestBody.Should().Contain("\"token\":\"fcm-device-token-123\"");
        handler.LastRequestBody.Should().Contain("\"title\":\"Test Title\"");
        handler.LastRequestBody.Should().Contain("\"body\":\"Test Body\"");
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "Invalid token")]
    [InlineData(HttpStatusCode.Unauthorized, "Auth failed")]
    [InlineData(HttpStatusCode.InternalServerError, "Server error")]
    public async Task SendAsync_WhenNonSuccessStatusCode_ReturnsFailureResult(HttpStatusCode statusCode, string responseBody)
    {
        using MockHttpMessageHandler handler = new(statusCode, responseBody);
        FcmPushProvider provider = CreateProvider(handler);

        PushDeliveryResult result = await provider.SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be($"FCM returned HTTP {(int)statusCode}.");
        result.ErrorMessage.Should().NotContain(responseBody);
    }

    [Fact]
    public async Task SendAsync_WhenHttpClientThrows_RedactsExceptionMessage()
    {
        using ThrowingHttpMessageHandler handler = new(new HttpRequestException("Network error"));
        FcmPushProvider provider = CreateProvider(handler);

        PushDeliveryResult result = await provider.SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().NotContain("Network error");
        result.Uncertain.Should().BeTrue();
    }

    [Fact]
    public async Task SendAsync_WhenTaskCanceled_ReturnsFailureResult()
    {
        using ThrowingHttpMessageHandler handler = new(new TaskCanceledException("Timeout"));
        FcmPushProvider provider = CreateProvider(handler);

        PushDeliveryResult result = await provider.SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().NotContain("Timeout");
        result.Uncertain.Should().BeTrue();
    }

    [Fact]
    public async Task SendAsync_SetsJsonContentType()
    {
        using MockHttpMessageHandler handler = new(HttpStatusCode.OK);
        FcmPushProvider provider = CreateProvider(handler);

        await provider.SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);

        handler.LastRequest!.Content!.Headers.ContentType!.MediaType.Should().Be("application/json");
    }

    [Fact]
    public async Task SendAsync_PayloadContainsMessageWrapper()
    {
        using MockHttpMessageHandler handler = new(HttpStatusCode.OK);
        FcmPushProvider provider = CreateProvider(handler);

        await provider.SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);

        handler.LastRequestBody.Should().Contain("\"message\":");
        handler.LastRequestBody.Should().Contain("\"notification\":");
    }

    [Fact]
    public async Task SendAsync_WhenNonSuccessStatusCode_RedactsProviderResponseAndLogs()
    {
        using MockHttpMessageHandler handler = new(HttpStatusCode.NotFound, "NOT_FOUND " + DeviceToken);
        using HttpClient http = new(handler);
        CaptureLogger logger = new();
        FcmPushProvider provider = new(http, Credential, logger);

        PushDeliveryResult result = await provider.SendAsync(_message, DeviceToken, TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("404");
        result.ErrorMessage.Should().NotContain("NOT_FOUND").And.NotContain(DeviceToken);
        logger.Entries.Should().ContainSingle().Which.Should().Contain("404").And.NotContain("NOT_FOUND").And.NotContain(DeviceToken)
            .And.NotContain(Credential).And.NotContain(_message.Title).And.NotContain(_message.Body);
    }

    private sealed class CaptureLogger : ILogger<FcmPushProvider>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Entries.Add(formatter(state, exception) + exception?.Message);
    }
}
