using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Kernel.Errors;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Api.Tests.Integration;

/// <summary>
/// Checks problem responses for selected authentication and MFA failures, including passwordless throttling.
/// </summary>
[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class AuthErrorContractTests : IDisposable
{
    private const string AuthBase = "/v1/identity/auth";
    private const string MfaBase = "/v1/identity/mfa";
    private const string AdminEmail = "admin@wallow.test";
    private const string Password = "Password1!";

    private readonly HttpClient _client;
    private readonly ErrorCatalog _catalog;

    public AuthErrorContractTests(WallowApiFactory factory)
    {
        _client = factory.CreateClient();
        _catalog = factory.Services.GetRequiredService<ErrorCatalog>();
    }

    public void Dispose() => _client.Dispose();

    [Fact]
    public async Task Login_With_Unknown_Email_Collapses_Into_Invalid_Credentials()
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync($"{AuthBase}/login", new { email = $"{Guid.NewGuid():N}@nobody.test", password = Password, rememberMe = false }, cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await AssertProblemAsync(response, 401, IdentityErrors.AuthInvalidCredentials);
    }

    [Fact]
    public async Task Login_Before_Confirming_Email_Returns_403_Email_Not_Confirmed()
    {
        string email = await RegisterFreshUserAsync();

        HttpResponseMessage response = await _client.PostAsJsonAsync($"{AuthBase}/login", new { email, password = Password, rememberMe = false }, cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await AssertProblemAsync(response, 403, IdentityErrors.AuthEmailNotConfirmed);
    }

    [Fact]
    public async Task Mfa_Verify_Without_A_Partial_Session_Returns_401_Session_Missing()
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync($"{AuthBase}/mfa/verify", new { code = "000000", useBackupCode = false }, cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await AssertProblemAsync(response, 401, IdentityErrors.MfaSessionMissing);
    }

    [Fact]
    public async Task External_Login_With_An_Unknown_Provider_Returns_400_Provider_Unsupported()
    {
        // Use a nonempty provider to reach provider lookup after model validation.
        HttpResponseMessage response = await _client.GetAsync($"{AuthBase}/external-login?provider=Nope&returnUrl=/", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await AssertProblemAsync(response, 400, IdentityErrors.AuthProviderUnsupported);
    }

    [Fact]
    public async Task Exchange_Ticket_With_Garbage_Returns_401_Ticket_Invalid()
    {
        HttpResponseMessage response = await _client.GetAsync($"{AuthBase}/exchange-ticket?ticket=not-a-ticket", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await AssertProblemAsync(response, 401, IdentityErrors.AuthTicketInvalid);
    }

    [Fact]
    public async Task Register_With_Mismatched_Passwords_Returns_400_Passwords_Do_Not_Match()
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync($"{AuthBase}/register", new { email = $"{Guid.NewGuid():N}@nobody.test", password = Password, confirmPassword = "Different1!" }, cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await AssertProblemAsync(response, 400, IdentityErrors.AuthPasswordsDoNotMatch);
    }

    [Fact]
    public async Task Register_With_A_Taken_Email_Returns_409_Email_Taken()
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync($"{AuthBase}/register", new { email = AdminEmail, password = Password, confirmPassword = Password }, cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await AssertProblemAsync(response, 409, IdentityErrors.AuthEmailTaken);
    }

    [Fact]
    public async Task Reset_Password_With_A_Bad_Token_Returns_400_Token_Invalid()
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync($"{AuthBase}/reset-password", new { email = AdminEmail, token = "bad-token", newPassword = Password }, cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await AssertProblemAsync(response, 400, IdentityErrors.AuthTokenInvalid);
    }

    [Fact]
    public async Task Verify_Email_With_A_Bad_Token_Returns_400_Token_Invalid()
    {
        HttpResponseMessage response = await _client.GetAsync($"{AuthBase}/verify-email?email={Uri.EscapeDataString(AdminEmail)}&token=bad-token", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await AssertProblemAsync(response, 400, IdentityErrors.AuthTokenInvalid);
    }

    [Fact]
    public async Task Magic_Link_Verify_With_Garbage_Returns_400_Token_Invalid()
    {
        HttpResponseMessage response = await _client.GetAsync($"{AuthBase}/passwordless/magic-link/verify?token=garbage", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await AssertProblemAsync(response, 400, IdentityErrors.AuthTokenInvalid);
    }

    [Fact]
    public async Task Otp_Verify_With_An_Unknown_Code_Returns_401_Otp_Invalid()
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync($"{AuthBase}/passwordless/otp/verify", new { email = $"{Guid.NewGuid():N}@nobody.test", code = "000000", rememberMe = false }, cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await AssertProblemAsync(response, 401, IdentityErrors.AuthOtpInvalid);
    }

    [Fact]
    public async Task Passwordless_Throttle_Returns_429_With_Retry_After()
    {
        // Unknown addresses still consume the per-address send limit.
        string email = $"{Guid.NewGuid():N}@nobody.test";
        HttpResponseMessage response = await _client.PostAsJsonAsync($"{AuthBase}/passwordless/otp", new { email }, cancellationToken: TestContext.Current.CancellationToken);
        for (int attempt = 0; attempt < 10 && response.StatusCode != HttpStatusCode.TooManyRequests; attempt++)
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            response = await _client.PostAsJsonAsync($"{AuthBase}/passwordless/otp", new { email }, cancellationToken: TestContext.Current.CancellationToken);
        }

        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter.Should().NotBeNull();
        response.Headers.RetryAfter!.Delta.Should().BeGreaterThan(TimeSpan.Zero);
        await AssertProblemAsync(response, 429, SharedErrors.RateLimitExceeded);
    }

    [Fact]
    public async Task Mfa_Status_Unauthenticated_Returns_401_Problem()
    {
        HttpResponseMessage response = await _client.GetAsync($"{MfaBase}/status", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await AssertProblemAsync(response, 401, SharedErrors.Unauthenticated);
    }

    [Fact]
    public async Task Mfa_Enroll_Without_A_Session_Returns_401_Session_Missing()
    {
        HttpResponseMessage response = await _client.PostAsync($"{MfaBase}/enroll/totp", content: null, cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await AssertProblemAsync(response, 401, IdentityErrors.MfaSessionMissing);
    }

    [Fact]
    public async Task Mfa_Enrollment_Token_Exchange_With_Garbage_Returns_401_Token_Invalid()
    {
        HttpResponseMessage response = await _client.PostAsync($"{MfaBase}/enroll/exchange-token?token=garbage", content: null, cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await AssertProblemAsync(response, 401, IdentityErrors.MfaEnrollmentTokenInvalid);
    }

    private async Task<string> RegisterFreshUserAsync()
    {
        string email = $"{Guid.NewGuid():N}@nobody.test";
        HttpResponseMessage registered = await _client.PostAsJsonAsync(
            $"{AuthBase}/register", new { email, password = Password, confirmPassword = Password });
        registered.StatusCode.Should().Be(HttpStatusCode.OK);
        return email;
    }

    private Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, int expectedStatus, ErrorCatalogEntry expected) =>
    response.AssertProblemAsync(_catalog, expectedStatus, expected);
}
