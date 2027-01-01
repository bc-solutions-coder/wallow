using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Sms.Interfaces;
using Wallow.Notifications.Infrastructure.Extensions;
using Wallow.Notifications.Infrastructure.Services;

namespace Wallow.Notifications.Tests.Infrastructure.Services;

public sealed class TwilioSmsProviderTests : IDisposable
{
    private const string AccountSid = "AC_test_account_sid";
    private const string AuthToken = "test_auth_token";
    private const string FromNumber = "+15551234567";

    private readonly IOptions<TwilioSettings> _settings = Options.Create(new TwilioSettings
    {
        AccountSid = AccountSid,
        AuthToken = AuthToken,
        FromNumber = FromNumber
    });

    private MockHttpMessageHandler? _handler;
    private HttpClient? _httpClient;

#pragma warning disable CA2000 // Test logger factory is not disposed.
    private static ILogger<TwilioSmsProvider> CreateLogger()
    {
        return LoggerFactory.Create(b => b.AddSimpleConsole().SetMinimumLevel(LogLevel.Trace))
            .CreateLogger<TwilioSmsProvider>();
    }
#pragma warning restore CA2000

    private TwilioSmsProvider CreateSut(HttpMessageHandler handler)
    {
        _httpClient = new HttpClient(handler);
        return new TwilioSmsProvider(_httpClient, _settings, CreateLogger());
    }

    [Theory]
    [InlineData("AccountSid")]
    [InlineData("AuthToken")]
    [InlineData("FromNumber")]
    public async Task RemovingAnyRequiredSettingDisablesDirectTwilio(string setting)
    {
        using ConfigurationManager config = new()
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=unused",
            ["Notifications:Mode"] = "direct",
            ["TwilioSettings:AccountSid"] = AccountSid,
            ["TwilioSettings:AuthToken"] = AuthToken,
            ["TwilioSettings:FromNumber"] = FromNumber
        };
        config[$"TwilioSettings:{setting}"] = " ";
        ServiceCollection services = new();
        services.AddNotificationsModule(config);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        scope.ServiceProvider.GetService<TwilioSmsProvider>().Should().BeNull();
        ISmsProvider sms = scope.ServiceProvider.GetRequiredService<ISmsProvider>();
        SmsDeliveryResult result = await sms.SendAsync("+15559876543", "synthetic-marker", TestContext.Current.CancellationToken);
        result.Suppressed.Should().BeTrue();
        result.Success.Should().BeFalse();
    }

    [Fact]
    public async Task RegistrationUsesClientWithRequestLoggingAndRetriesRemoved()
    {
        using ConfigurationManager config = new()
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=unused",
            ["TwilioSettings:AccountSid"] = AccountSid,
            ["TwilioSettings:AuthToken"] = AuthToken,
            ["TwilioSettings:FromNumber"] = FromNumber
        };
        ServiceCollection services = new();
        services.AddNotificationsModule(config);
        _handler = new MockHttpMessageHandler(HttpStatusCode.BadRequest, """{"message":"synthetic-marker"}""");
        _httpClient = new HttpClient(_handler);
        IHttpClientFactory clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(Arg.Any<string>()).Returns(_httpClient);
        services.AddSingleton(clients);
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        ISmsProvider sms = scope.ServiceProvider.GetRequiredService<ISmsProvider>();
        SmsDeliveryResult result = await sms.SendAsync("+15559876543", "synthetic-marker", TestContext.Current.CancellationToken);
        result.ErrorMessage.Should().Be("SMS rejected.");
        clients.Received(1).CreateClient(nameof(TwilioSmsProvider));
    }

    [Fact]
    public async Task SendAsync_SuccessResponse_ReturnsSuccessWithSid()
    {
        string responseJson = """{"sid": "SM_test_message_sid", "status": "queued"}""";
        _handler = new MockHttpMessageHandler(HttpStatusCode.OK, responseJson);
        TwilioSmsProvider sut = CreateSut(_handler);

        SmsDeliveryResult result = await sut.SendAsync("+15559876543", "Hello from tests", TestContext.Current.CancellationToken);

        result.Success.Should().BeTrue();
        result.MessageSid.Should().Be("SM_test_message_sid");
        result.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_SuccessResponse_SendsCorrectAuthorizationHeader()
    {
        _handler = new MockHttpMessageHandler(HttpStatusCode.OK, """{"sid": "SM1"}""");
        TwilioSmsProvider sut = CreateSut(_handler);

        await sut.SendAsync("+15559876543", "test", TestContext.Current.CancellationToken);

        string expectedCredentials = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{AccountSid}:{AuthToken}"));
        _handler.LastRequest!.Headers.Authorization.Should().NotBeNull();
        _handler.LastRequest.Headers.Authorization!.Scheme.Should().Be("Basic");
        _handler.LastRequest.Headers.Authorization.Parameter.Should().Be(expectedCredentials);
    }

    [Fact]
    public async Task SendAsync_SuccessResponse_PostsToCorrectUrl()
    {
        _handler = new MockHttpMessageHandler(HttpStatusCode.OK, """{"sid": "SM1"}""");
        TwilioSmsProvider sut = CreateSut(_handler);

        await sut.SendAsync("+15559876543", "test", TestContext.Current.CancellationToken);

        string expectedUrl = $"https://api.twilio.com/2010-04-01/Accounts/{AccountSid}/Messages.json";
        _handler.LastRequest!.RequestUri!.ToString().Should().Be(expectedUrl);
        _handler.LastRequest.Method.Should().Be(HttpMethod.Post);
    }

    [Fact]
    public async Task SendAsync_SuccessResponse_SendsCorrectFormData()
    {
        _handler = new MockHttpMessageHandler(HttpStatusCode.OK, """{"sid": "SM1"}""");
        TwilioSmsProvider sut = CreateSut(_handler);

        await sut.SendAsync("+15559876543", "Hello from tests", TestContext.Current.CancellationToken);

        _handler.LastRequestBody.Should().Contain("To=%2B15559876543");
        _handler.LastRequestBody.Should().Contain("From=%2B15551234567");
        _handler.LastRequestBody.Should().Contain("Body=Hello+from+tests");
    }

    [Fact]
    public async Task SendAsync_SuccessResponseWithoutSid_ReturnsSuccessWithNullSid()
    {
        _handler = new MockHttpMessageHandler(HttpStatusCode.OK, """{"status": "queued"}""");
        TwilioSmsProvider sut = CreateSut(_handler);

        SmsDeliveryResult result = await sut.SendAsync("+15559876543", "test", TestContext.Current.CancellationToken);

        result.Success.Should().BeTrue();
        result.MessageSid.Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_ErrorResponse_ReturnsFailureWithErrorMessage()
    {
        string responseJson = """{"message": "The 'To' number is not a valid phone number"}""";
        _handler = new MockHttpMessageHandler(HttpStatusCode.BadRequest, responseJson);
        TwilioSmsProvider sut = CreateSut(_handler);

        SmsDeliveryResult result = await sut.SendAsync("invalid-number", "test", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.MessageSid.Should().BeNull();
        result.ErrorMessage.Should().Be("SMS rejected.");
    }

    [Fact]
    public async Task SendAsync_ErrorResponseWithoutMessage_DiscardsReasonPhrase()
    {
        _handler = new MockHttpMessageHandler(HttpStatusCode.InternalServerError, """{}""");
        TwilioSmsProvider sut = CreateSut(_handler);

        SmsDeliveryResult result = await sut.SendAsync("+15559876543", "test", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task SendAsync_HttpException_DiscardsExceptionMessage()
    {
        using ThrowingHttpMessageHandler handler = new(new HttpRequestException("Network error"));
        TwilioSmsProvider sut = CreateSut(handler);

        SmsDeliveryResult result = await sut.SendAsync("+15559876543", "test", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("SMS acceptance unconfirmed.");
    }

    [Fact]
    public async Task SendAsync_UnauthorizedResponse_ReturnsFailure()
    {
        string responseJson = """{"message": "Authenticate"}""";
        _handler = new MockHttpMessageHandler(HttpStatusCode.Unauthorized, responseJson);
        TwilioSmsProvider sut = CreateSut(_handler);

        SmsDeliveryResult result = await sut.SendAsync("+15559876543", "test", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("SMS rejected.");
    }

    [Fact]
    public async Task SendAsync_RateLimitedResponse_ReturnsFailureWithMessage()
    {
        string responseJson = """{"message": "Rate limit exceeded"}""";
        _handler = new MockHttpMessageHandler(HttpStatusCode.TooManyRequests, responseJson);
        TwilioSmsProvider sut = CreateSut(_handler);

        SmsDeliveryResult result = await sut.SendAsync("+15559876543", "test", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("SMS rejected.");
    }

    [Fact]
    public async Task SendAsync_SuccessWithNullSidValue_ReturnsNullSid()
    {
        string responseJson = """{"sid": null, "status": "queued"}""";
        _handler = new MockHttpMessageHandler(HttpStatusCode.OK, responseJson);
        TwilioSmsProvider sut = CreateSut(_handler);

        SmsDeliveryResult result = await sut.SendAsync("+15559876543", "test", TestContext.Current.CancellationToken);

        result.Success.Should().BeTrue();
        result.MessageSid.Should().BeNull();
    }

    [Fact]
    public async Task SendAsync_ErrorResponseWithNullMessageValue_DiscardsReasonPhrase()
    {
        string responseJson = """{"message": null}""";
        _handler = new MockHttpMessageHandler(HttpStatusCode.BadRequest, responseJson);
        TwilioSmsProvider sut = CreateSut(_handler);

        SmsDeliveryResult result = await sut.SendAsync("+15559876543", "test", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("SMS rejected.");
    }

    [Fact]
    public async Task SendAsync_ForbiddenResponse_ReturnsFailure()
    {
        string responseJson = """{"message": "Permission denied"}""";
        _handler = new MockHttpMessageHandler(HttpStatusCode.Forbidden, responseJson);
        TwilioSmsProvider sut = CreateSut(_handler);

        SmsDeliveryResult result = await sut.SendAsync("+15559876543", "test", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("SMS rejected.");
    }

    [Fact]
    public async Task SendAsync_TaskCanceledException_ReturnsFailure()
    {
        using ThrowingHttpMessageHandler handler = new(new TaskCanceledException("Request timed out"));
        TwilioSmsProvider sut = CreateSut(handler);

        SmsDeliveryResult result = await sut.SendAsync("+15559876543", "test", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("SMS acceptance unconfirmed.");
    }

    [Fact]
    public async Task SendAsync_EmptyBody_SendsRequest()
    {
        _handler = new MockHttpMessageHandler(HttpStatusCode.OK, """{"sid": "SM1"}""");
        TwilioSmsProvider sut = CreateSut(_handler);

        SmsDeliveryResult result = await sut.SendAsync("+15559876543", "", TestContext.Current.CancellationToken);

        result.Success.Should().BeTrue();
        _handler.LastRequestBody.Should().Contain("Body=");
    }

    [Fact]
    public async Task SendAsync_ServiceUnavailable_ReturnsFailure()
    {
        string responseJson = """{"message": "Service temporarily unavailable"}""";
        _handler = new MockHttpMessageHandler(HttpStatusCode.ServiceUnavailable, responseJson);
        TwilioSmsProvider sut = CreateSut(_handler);

        SmsDeliveryResult result = await sut.SendAsync("+15559876543", "test", TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("SMS rejected.");
    }

    public void Dispose()
    {
        _httpClient?.Dispose();
        _handler?.Dispose();
        GC.SuppressFinalize(this);
    }
}
