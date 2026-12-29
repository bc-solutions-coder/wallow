using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wallow.Inquiries.Domain.Errors;
using Wallow.Shared.Contracts.Setup;
using Wallow.Shared.Kernel.Errors;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Api.Tests.Integration;

/// <summary>
/// Checks the shared HTTP problem contract across selected routing, authentication, validation and server failures.
/// </summary>
[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class ErrorContractTests : IDisposable
{
    private const string BrowserAccept = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8";

    private readonly WallowApiFactory _factory;
    private readonly WebApplicationFactory<Program> _withProbe;
    private readonly HttpClient _client;
    private readonly HttpClient _probeClient;
    private readonly ErrorCatalog _catalog;

    public ErrorContractTests(WallowApiFactory factory)
    {
        _factory = factory;
        _withProbe = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddControllers().AddApplicationPart(typeof(FailureProbeController).Assembly)));
        _client = factory.CreateClient();
        _probeClient = _withProbe.CreateClient();
        _catalog = factory.Services.GetRequiredService<ErrorCatalog>();
    }

    public void Dispose()
    {
        _probeClient.Dispose();
        _client.Dispose();
        _withProbe.Dispose();
    }

    [Fact]
    public async Task Unmatched_Path_Returns_404_Problem_Not_A_Challenge()
    {
        // Exercise a browser-style Accept header.
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/identity/setup");
        request.Headers.TryAddWithoutValidation("Accept", BrowserAccept);

        HttpResponseMessage response = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        await AssertProblemAsync(response, 404, SharedErrors.NotFound.Code);
    }

    [Fact]
    public async Task Wrong_Method_Returns_405_Problem()
    {
        // Authenticate so authorization does not mask the method-not-allowed response.
        using HttpRequestMessage request = new(HttpMethod.Delete, "/v1/identity/setup/status");
        AsAdmin(request);

        HttpResponseMessage response = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        await AssertProblemAsync(response, 405, SharedErrors.MethodNotAllowed.Code);
    }

    [Fact]
    public async Task Unauthenticated_Protected_Endpoint_Returns_401_Problem()
    {
        HttpResponseMessage response = await _client.GetAsync("/v1/identity/users/me", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await AssertProblemAsync(response, 401, SharedErrors.Unauthenticated.Code);
    }

    [Fact]
    public async Task Unauthenticated_Browser_Navigation_Gets_A_Body_Not_A_Download()
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/v1/identity/users/me");
        request.Headers.TryAddWithoutValidation("Accept", BrowserAccept);

        HttpResponseMessage response = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await AssertProblemAsync(response, 401, SharedErrors.Unauthenticated.Code);
    }

    [Fact]
    public async Task Organizationless_Caller_On_A_Tenant_Endpoint_Returns_403_Problem()
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/v1/identity/users");
        AsAdmin(request);
        request.Headers.TryAddWithoutValidation("X-Test-No-Organization", "true");

        HttpResponseMessage response = await _client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        JsonElement body = await AssertProblemAsync(response, 403, SharedErrors.Forbidden.Code);
        body.GetProperty("detail").GetString().Should().Contain("organization");
    }

    [Fact]
    public async Task Automatic_Model_Validation_Returns_400_With_CamelCase_Errors()
    {
        HttpResponseMessage response = await _probeClient.PostAsJsonAsync($"{FailureProbeController.ProbePath}/validate", new { branding = new { } }, cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        JsonElement body = await AssertProblemAsync(
            response, 400, SharedErrors.ValidationFailed.Code, expectErrors: true);
        body.GetProperty("detail").GetString().Should().Be(SharedErrors.ValidationFailed.DefaultMessage);
        JsonElement errors = body.GetProperty("errors");
        errors.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo(["name", "branding.displayName"]);
        errors.GetProperty("name").ValueKind.Should().Be(JsonValueKind.Array);
        errors.GetProperty("name").GetArrayLength().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task FluentValidation_Failure_Returns_400_With_CamelCase_Dotted_Errors()
    {
        HttpResponseMessage response = await _probeClient.PostAsync($"{FailureProbeController.ProbePath}/fluent", content: null, cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        JsonElement body = await AssertProblemAsync(
            response, 400, SharedErrors.ValidationFailed.Code, expectErrors: true);
        body.GetProperty("detail").GetString().Should().Be(SharedErrors.ValidationFailed.DefaultMessage);
        JsonElement errors = body.GetProperty("errors");
        errors.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo(["branding.displayName", "name"]);
        errors.GetProperty("branding.displayName").EnumerateArray().Select(message => message.GetString())
            .Should().Equal("Display name is required.", "Display name must be shorter.");
    }

    [Fact]
    public async Task Missing_Tenant_Returns_A_Dedicated_403_With_User_Safe_Detail()
    {
        HttpResponseMessage response = await _probeClient.GetAsync($"{FailureProbeController.ProbePath}/tenant-required", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        JsonElement body = await AssertProblemAsync(response, 403, "Tenant.Required");
        body.GetProperty("detail").GetString().Should().Be("An organization is required to do this.");
    }

    [Fact]
    public async Task Failed_Result_Returns_The_Catalogued_Status_And_Code()
    {
        HttpResponseMessage response = await _probeClient.GetAsync($"{FailureProbeController.ProbePath}/business-rule", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        JsonElement body = await AssertProblemAsync(response, 422, InquiriesErrors.InvalidStatusTransition.Code);
        body.GetProperty("detail").GetString().Should().Be(InquiriesErrors.InvalidStatusTransition.DefaultMessage);
    }

    [Fact]
    public async Task Failure_Kind_Result_Redacts_The_Override_And_Preserves_The_Code()
    {
        HttpResponseMessage response = await _probeClient.GetAsync($"{FailureProbeController.ProbePath}/failure-result", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        JsonElement body = await AssertProblemAsync(response, 500, "Mfa.UpdateFailed");
        body.GetProperty("detail").GetString().Should().Be(SharedErrors.ServerError.DefaultMessage);
        body.ToString().Should().NotContain("persistence");
    }

    [Fact]
    public async Task Rate_Limited_Request_Returns_429_Problem()
    {
        using WebApplicationFactory<Program> tightened = _factory.WithWebHostBuilder(builder =>
            builder.UseSetting("RateLimiting:Registration:PermitLimit", "1"));
        using HttpClient client = tightened.CreateClient();
        client.DefaultRequestHeaders.Add("Authorization", "Bearer test-token");
        client.DefaultRequestHeaders.Add("X-Test-User-Id", Guid.NewGuid().ToString());

        // Consume a permit with an invalid body instead of creating an organization.
        using HttpResponseMessage allowed = await client.PostAsJsonAsync("/v1/identity/organizations", new { }, cancellationToken: TestContext.Current.CancellationToken);
        allowed.StatusCode.Should().NotBe(HttpStatusCode.TooManyRequests);
        HttpResponseMessage response = await client.PostAsJsonAsync("/v1/identity/organizations", new { }, cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        response.Headers.Contains("Retry-After").Should().BeTrue();
        await AssertProblemAsync(response, 429, SharedErrors.RateLimitExceeded.Code);
    }

    [Fact]
    public async Task Setup_Required_Returns_503_Problem_With_The_Generic_Detail()
    {
        using WebApplicationFactory<Program> setupRequired = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ISetupStatusProvider>();
                services.AddSingleton<ISetupStatusProvider, SetupRequiredProvider>();
            }));
        using HttpClient client = setupRequired.CreateClient();
        using HttpRequestMessage request = new(HttpMethod.Get, "/v1/identity/users/me");
        AsAdmin(request);

        HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        JsonElement body = await AssertProblemAsync(response, 503, SharedErrors.SetupRequired.Code);
        body.GetProperty("detail").GetString().Should().Be(SharedErrors.ServerError.DefaultMessage);
    }

    [Fact]
    public async Task Unhandled_Exception_Returns_500_With_The_Generic_Detail_And_No_Exception()
    {
        HttpResponseMessage response = await _probeClient.GetAsync($"{FailureProbeController.ProbePath}/throw", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        JsonElement body = await AssertProblemAsync(response, 500, SharedErrors.ServerError.Code);
        body.GetProperty("detail").GetString().Should().Be(SharedErrors.ServerError.DefaultMessage);
        body.ToString().Should().NotContain("internal detail");
    }

    private static void AsAdmin(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer test-token");
        request.Headers.TryAddWithoutValidation("X-Test-User-Id", TestConstants.AdminUserId.ToString());
        request.Headers.TryAddWithoutValidation("X-Test-Roles", "admin");
    }

    private Task<JsonElement> AssertProblemAsync(
    HttpResponseMessage response,
    int expectedStatus,
    string expectedCode,
    bool expectErrors = false) =>
    response.AssertProblemAsync(_catalog, expectedStatus, expectedCode, expectErrors);

    private sealed class SetupRequiredProvider : ISetupStatusProvider
    {
        public Task<bool> IsSetupRequiredAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }
}
