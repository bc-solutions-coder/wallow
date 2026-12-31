using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Identity;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.OAuth2;

/// <summary>
/// Checks membership status during first-party authorization and refresh,
/// including global-admin admission without membership and token rejection after suspension.
/// </summary>
public sealed class MembershipStatusGateTests(WallowApiFactory factory)
    : IdentityIntegrationTestBase(factory)
{
    private const string Password = "Harness1234!";
    private const string ClientSecret = "membership-gate-client-secret";
    private const string Scope = "openid profile email roles";

    private static readonly string[] _clientScopes =
        ["openid", "profile", "email", "roles", "offline_access"];

    // Userinfo uses OpenIddict authentication. Match the HTTPS issuer used by the harness.
    private static readonly Uri _userinfo = new("https://localhost/connect/userinfo");

    [Fact]
    public async Task Authorize_ForAnActiveMembership_IssuesAToken()
    {
        Seed seed = await SeedAsync();
        await AuthorizationCodeFlowHarness.EnrollMemberAsync(ScopedServices, seed.OrganizationId, seed.UserId, "user", TestContext.Current.CancellationToken);

        using AuthorizationCodeFlowHarness harness = new(Factory);
        await harness.SignInAsync(seed.Email, Password);

        TokenOutcome tokens = await harness.AcquireTokensAsync(
            seed.ClientId, ClientSecret, Scope, organization: seed.OrganizationId.ToString());

        tokens.StatusCode.Should().Be(HttpStatusCode.OK, tokens.Body);
    }

    [Fact]
    public async Task Authorize_ForAPendingMembership_IssuesNoCode()
    {
        Seed seed = await SeedAsync();
        await AddMembershipAsync(Membership.RequestAccess(
            seed.UserId, OrganizationId.Create(seed.OrganizationId), TimeProvider.System));

        AuthorizeOutcome authorize = await AuthorizeAsync(seed);

        authorize.Code.Should().BeNull(authorize.Location?.ToString());

        // Pending first-party enrollment redirects to the access-request screen.
        authorize.Location?.ToString().Should().EndWith("/access-request");
        authorize.Error.Should().BeNull();
    }

    [Fact]
    public async Task Authorize_ForASuspendedMembership_IssuesNoCode()
    {
        Seed seed = await SeedAsync();
        await AuthorizationCodeFlowHarness.EnrollMemberAsync(ScopedServices, seed.OrganizationId, seed.UserId, "user", TestContext.Current.CancellationToken);

        await SuspendAsync(seed);

        AuthorizeOutcome authorize = await AuthorizeAsync(seed);

        authorize.Code.Should().BeNull(authorize.Location?.ToString());
        authorize.Error.Should().Be("membership_suspended");
    }

    [Fact]
    public async Task Authorize_ForADeniedMembership_IssuesNoCode()
    {
        Seed seed = await SeedAsync();
        Membership membership = Membership.RequestAccess(
            seed.UserId, OrganizationId.Create(seed.OrganizationId), TimeProvider.System);
        membership.Deny(seed.OwnerId, TimeProvider.System);
        await AddMembershipAsync(membership);

        AuthorizeOutcome authorize = await AuthorizeAsync(seed);

        authorize.Code.Should().BeNull(authorize.Location?.ToString());
        authorize.Error.Should().Be("membership_denied");
    }

    [Fact]
    public async Task Authorize_ForAGlobalAdminHoldingNoMembership_IssuesAToken()
    {
        Seed seed = await SeedAsync();

        UserManager<WallowUser> users = ScopedServices.GetRequiredService<UserManager<WallowUser>>();
        WallowUser user = await users.FindByIdAsync(seed.UserId.ToString())
            ?? throw new InvalidOperationException("The seeded user is missing.");
        IdentityResult granted = await users.AddClaimAsync(
            user, new Claim(ClaimsPrincipalExtensions.GlobalAdminClaimType, "true"));
        granted.Succeeded.Should().BeTrue();

        using AuthorizationCodeFlowHarness harness = new(Factory);
        await harness.SignInAsync(seed.Email, Password);

        TokenOutcome tokens = await harness.AcquireTokensAsync(
            seed.ClientId, ClientSecret, Scope, organization: seed.OrganizationId.ToString());

        tokens.StatusCode.Should().Be(HttpStatusCode.OK, tokens.Body);
    }

    [Fact]
    public async Task Refresh_AfterTheMembershipIsSuspended_IsRefused()
    {
        Seed seed = await SeedAsync();
        await AuthorizationCodeFlowHarness.EnrollMemberAsync(ScopedServices, seed.OrganizationId, seed.UserId, "user", TestContext.Current.CancellationToken);

        using AuthorizationCodeFlowHarness harness = new(Factory);
        await harness.SignInAsync(seed.Email, Password);

        TokenOutcome tokens = await harness.AcquireTokensAsync(
            seed.ClientId, ClientSecret, $"{Scope} offline_access", organization: seed.OrganizationId.ToString());
        tokens.RefreshToken.Should().NotBeNullOrEmpty(tokens.Body);

        await SuspendAsync(seed);

        TokenOutcome refreshed = await harness.RefreshAsync(
            seed.ClientId, ClientSecret, tokens.RefreshToken!);

        refreshed.AccessToken.Should().BeNull(refreshed.Body);
        refreshed.Error.Should().Be("invalid_grant");
    }

    [Fact]
    public async Task Suspending_RejectsAnAccessTokenIssuedBeforeIt()
    {
        Seed seed = await SeedAsync();
        await AuthorizationCodeFlowHarness.EnrollMemberAsync(ScopedServices, seed.OrganizationId, seed.UserId, "user", TestContext.Current.CancellationToken);

        using AuthorizationCodeFlowHarness harness = new(Factory);
        await harness.SignInAsync(seed.Email, Password);

        TokenOutcome tokens = await harness.AcquireTokensAsync(
            seed.ClientId, ClientSecret, Scope, organization: seed.OrganizationId.ToString());
        tokens.AccessToken.Should().NotBeNullOrEmpty(tokens.Body);

        harness.Client.DefaultRequestHeaders.Add("Authorization", $"Bearer {tokens.AccessToken}");

        await AssertUserinfoAsync(harness.Client, seed.UserId, HttpStatusCode.OK, TestContext.Current.CancellationToken);

        IMembershipReviewService review = ScopedServices.GetRequiredService<IMembershipReviewService>();
        await review.SuspendAsync(seed.OrganizationId, seed.UserId, seed.OwnerId, TestContext.Current.CancellationToken);

        await AssertUserinfoAsync(harness.Client, seed.UserId, HttpStatusCode.Unauthorized, TestContext.Current.CancellationToken);
    }

    private static async Task AssertUserinfoAsync(HttpClient client, Guid userId, HttpStatusCode expected, CancellationToken ct)
    {
        foreach (HttpMethod verb in new[] { HttpMethod.Get, HttpMethod.Post })
        {
            using HttpRequestMessage request = new(verb, _userinfo);
            if (verb == HttpMethod.Post)
            {
                request.Content = new FormUrlEncodedContent([]);
            }

            using HttpResponseMessage response = await client.SendAsync(request, ct);
            response.StatusCode.Should().Be(expected, $"{verb} must enforce the same membership as the token issuer");
            if (expected == HttpStatusCode.OK)
            {
                JsonElement claims = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
                claims.GetProperty("sub").GetGuid().Should().Be(userId);
            }
        }
    }

    private async Task SuspendAsync(Seed seed)
    {
        IMembershipRepository memberships = ScopedServices.GetRequiredService<IMembershipRepository>();
        Membership membership = await memberships.GetAsync(seed.UserId, seed.OrganizationId)
            ?? throw new InvalidOperationException("Enrolling the member wrote no membership.");

        membership.Suspend(seed.OwnerId, TimeProvider.System);
        await memberships.SaveChangesAsync();
    }

    private async Task<AuthorizeOutcome> AuthorizeAsync(Seed seed)
    {
        using AuthorizationCodeFlowHarness harness = new(Factory);
        await harness.SignInAsync(seed.Email, Password);
        return await harness.AuthorizeAsync(seed.ClientId, Scope, organization: seed.OrganizationId.ToString());
    }

    private async Task AddMembershipAsync(Membership membership)
    {
        IMembershipRepository memberships = ScopedServices.GetRequiredService<IMembershipRepository>();
        memberships.Add(membership);
        await memberships.SaveChangesAsync();
    }

    /// <summary>
    /// Uses another organization owner so each test can arrange the caller membership status.
    /// </summary>
    private async Task<Seed> SeedAsync()
    {
        string suffix = Guid.NewGuid().ToString("N");
        string email = $"membership-gate-{suffix}@wallow.dev";

        Guid userId = await AuthorizationCodeFlowHarness.CreateUserAsync(
            ScopedServices, email, Password);

        Guid ownerId = await AuthorizationCodeFlowHarness.CreateUserAsync(
            ScopedServices, $"membership-gate-owner-{suffix}@wallow.dev", Password);

        Guid organizationId = await AuthorizationCodeFlowHarness.CreateOrganizationAsync(
            ScopedServices, $"Membership Gate {suffix}", ownerId);

        string clientId = $"wallow-membership-gate-{suffix}";
        await AuthorizationCodeFlowHarness.RegisterClientAsync(
            ScopedServices, clientId, ClientSecret, tenantId: null, _clientScopes, firstParty: true);

        return new Seed(email, clientId, userId, ownerId, organizationId);
    }

    private sealed record Seed(
        string Email,
        string ClientId,
        Guid UserId,
        Guid OwnerId,
        Guid OrganizationId);
}
