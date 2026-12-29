using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.OAuth2;

/// <summary>
/// Checks authorize-context responses for registered redirect URIs and invalid requests.
/// The endpoint requires matching request parameters; these tests do not establish caller identity.
/// </summary>
public sealed class AuthorizeContextTests(WallowApiFactory factory) : IdentityIntegrationTestBase(factory)
{
    private const string ClientSecret = "authorize-context-secret";
    private const string ScopeName = "context.read";
    private const string ScopeDescription = "Read authorize-context things";

    private static readonly string[] _clientScopes = ["openid", "profile", ScopeName];

    [Fact]
    public async Task BoundClient_DescribesClientOrganizationAndScopes()
    {
        string clientId = "ctx-bound-client";
        Guid ownerId = await AuthorizationCodeFlowHarness.CreateUserAsync(
            ScopedServices, "ctx-owner@example.com", "CtxOwner1234!");
        Guid orgId = await AuthorizationCodeFlowHarness.CreateOrganizationAsync(ScopedServices, "Authorize Context Org", ownerId, TestContext.Current.CancellationToken);
        await AuthorizationCodeFlowHarness.RegisterClientAsync(ScopedServices, clientId, ClientSecret, orgId, _clientScopes, ct: TestContext.Current.CancellationToken);
        await EnsureScopeAsync();

        HttpResponseMessage response = await GetContextAsync(
            ReturnUrl(clientId, scope: $"openid {ScopeName}"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement context = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        context.GetProperty("clientId").GetString().Should().Be(clientId);
        context.GetProperty("displayName").GetString().Should().Be(clientId);
        context.GetProperty("organizationName").GetString().Should().Be("Authorize Context Org");
        context.GetProperty("firstParty").GetBoolean().Should().BeFalse();

        Dictionary<string, string?> scopes = context.GetProperty("scopes").EnumerateArray()
            .ToDictionary(
                s => s.GetProperty("name").GetString()!,
                s => s.GetProperty("description").GetString());
        scopes.Keys.Should().BeEquivalentTo("openid", ScopeName);
        scopes[ScopeName].Should().Be(ScopeDescription);
    }

    [Fact]
    public async Task ExplicitScopeParameter_NarrowsTheDescribedScopes()
    {
        string clientId = "ctx-narrowed-client";
        await AuthorizationCodeFlowHarness.RegisterClientAsync(ScopedServices, clientId, ClientSecret, null, _clientScopes, firstParty: true, ct: TestContext.Current.CancellationToken);
        await EnsureScopeAsync();

        HttpResponseMessage response = await GetContextAsync(
            ReturnUrl(clientId, scope: "openid profile"), scope: ScopeName);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement context = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        context.GetProperty("scopes").EnumerateArray()
            .Select(s => s.GetProperty("name").GetString())
            .Should().BeEquivalentTo([ScopeName], "the consent redirect's granted set wins over the embedded scope");
    }

    [Fact]
    public async Task FirstPartyClient_IsMarkedFirstPartyWithNoOrganization()
    {
        string clientId = "ctx-first-party-client";
        await AuthorizationCodeFlowHarness.RegisterClientAsync(ScopedServices, clientId, ClientSecret, null, _clientScopes, firstParty: true, ct: TestContext.Current.CancellationToken);

        HttpResponseMessage response = await GetContextAsync(ReturnUrl(clientId));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonElement context = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        context.GetProperty("firstParty").GetBoolean().Should().BeTrue();
        context.GetProperty("organizationName").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task RedirectUriTheClientNeverRegistered_IsNotFound()
    {
        string clientId = "ctx-redirect-probe-client";
        await AuthorizationCodeFlowHarness.RegisterClientAsync(ScopedServices, clientId, ClientSecret, null, _clientScopes, firstParty: true, ct: TestContext.Current.CancellationToken);

        HttpResponseMessage response = await GetContextAsync(
            ReturnUrl(clientId, redirectUri: "https://attacker.example.com/callback"));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RemovedAnonymousReadsByClientId_AnswerNotFound()
    {
        // Confirm the client is resolvable before checking that the old anonymous routes return 404.
        string clientId = "ctx-legacy-read-client";
        await AuthorizationCodeFlowHarness.RegisterClientAsync(ScopedServices, clientId, ClientSecret, null, _clientScopes, firstParty: true, ct: TestContext.Current.CancellationToken);

        HttpResponseMessage context = await GetContextAsync(ReturnUrl(clientId));
        context.StatusCode.Should().Be(HttpStatusCode.OK);

        HttpResponseMessage branding = await Client.GetAsync(new Uri($"/identity/apps/{clientId}/branding", UriKind.Relative), TestContext.Current.CancellationToken);
        HttpResponseMessage consentInfo = await Client.GetAsync(new Uri($"/identity/apps/consent-info/{clientId}", UriKind.Relative), TestContext.Current.CancellationToken);

        branding.StatusCode.Should().Be(HttpStatusCode.NotFound);
        consentInfo.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UnknownClient_IsNotFound()
    {
        HttpResponseMessage response = await GetContextAsync(ReturnUrl("ctx-no-such-client"));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/identity/users/me?client_id=x&redirect_uri=https%3A%2F%2Fexample.com%2Fcb")]
    [InlineData("https://evil.example.com/connect/authorize?client_id=x&redirect_uri=https%3A%2F%2Fexample.com%2Fcb")]
    [InlineData("/connect/authorize")]
    public async Task ReturnUrlThatIsNotAPendingAuthorizeRequest_IsNotFound(string returnUrl)
    {
        HttpResponseMessage response = await GetContextAsync(returnUrl);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static string ReturnUrl(
        string clientId,
        string redirectUri = AuthorizationCodeFlowHarness.RedirectUri,
        string scope = "openid profile")
        => "/connect/authorize?response_type=code" +
            $"&client_id={Uri.EscapeDataString(clientId)}" +
            $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
            $"&scope={Uri.EscapeDataString(scope)}";

    private async Task<HttpResponseMessage> GetContextAsync(string returnUrl, string? scope = null)
    {
        string url = $"/identity/auth/authorize-context?returnUrl={Uri.EscapeDataString(returnUrl)}";
        if (scope is not null)
        {
            url += $"&scope={Uri.EscapeDataString(scope)}";
        }

        return await Client.GetAsync(new Uri(url, UriKind.Relative));
    }

    private async Task EnsureScopeAsync()
    {
        IOpenIddictScopeManager scopes = ScopedServices.GetRequiredService<IOpenIddictScopeManager>();
        object? existing = await scopes.FindByNameAsync(ScopeName);
        if (existing is null)
        {
            await scopes.CreateAsync(new OpenIddictScopeDescriptor
            {
                Name = ScopeName,
                Description = ScopeDescription,
            });
        }
    }
}
