using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Api.Services;
using Wallow.Identity.IntegrationTests.OAuth2;
using Wallow.Identity.IntegrationTests.OrganizationClients;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.Organizations;

/// <summary>
/// Checks token refusal and registry cancellation after archive, followed by reactivation.
/// An individually suspended client must remain suspended after organization reactivation.
/// </summary>
[Trait("Category", "Integration")]
public class OrganizationArchiveRevocationTests(WallowApiFactory factory) : OrganizationClientsTestBase(factory)
{
    private const string LoginScope = "openid offline_access";

    [Fact]
    public async Task Archive_RevokesBoundClientAndMemberTokens_AndReactivateRestoresAccess()
    {
        Guid orgId = await OrganizationOwnedBySomeoneElseAsync("Archive Revocation Org");
        (Guid userId, string email) = await EnrollAndActAsync(orgId, "admin");
        (string clientId, string secret) = await RegisterApplicationAsync(orgId, "Archive App");
        TokenOutcome tokens = await SignInThroughAsync(email, clientId, secret);
        await HarnessTokenShouldBeAliveAsync(
            tokens.AccessToken!, "the token is alive until the organization is archived");
        CancellationToken clientStream = OpenRealtimeStreamAsync(userId, orgId, clientId);
        CancellationToken memberStream = OpenRealtimeStreamAsync(userId, orgId, clientId: null);

        HttpResponseMessage archived = await Client.PostAsync($"/identity/organizations/{orgId}/archive", null, TestContext.Current.CancellationToken);
        archived.StatusCode.Should().Be(HttpStatusCode.NoContent, await archived.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        await HarnessTokenShouldDieAsync(
            tokens.AccessToken!, "an archived organization's member tokens are dead");

        TokenOutcome refresh = await Harness.RefreshAsync(clientId, secret, tokens.RefreshToken!);
        refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized, refresh.Body);
        refresh.Error.Should().Be("invalid_client");

        AuthorizeOutcome refused = await Harness.AuthorizeAsync(clientId, LoginScope);
        refused.Error.Should().Be("organization_archived");
        refused.Location!.OriginalString.Should().NotStartWith(AuthorizationCodeFlowHarness.RedirectUri);
        refused.Location.OriginalString.Should().Contain("/error?");

        clientStream.IsCancellationRequested.Should().BeTrue("a bound client's realtime stream is hung up");
        memberStream.IsCancellationRequested.Should().BeTrue("a member's realtime stream is hung up");

        HttpResponseMessage reactivated = await Client.PostAsync($"/identity/organizations/{orgId}/reactivate", null, TestContext.Current.CancellationToken);
        reactivated.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Reactivation requires new consent before this client can issue fresh tokens.
        AuthorizeOutcome again = await Harness.AuthorizeAsync(clientId, LoginScope);
        again.ConsentToken.Should().NotBeNull(again.Location?.ToString());
        AuthorizeOutcome granted = await Harness.ConsentAsync(again, grant: true);
        granted.Code.Should().NotBeNullOrEmpty(granted.Body);
        TokenOutcome fresh = await Harness.ExchangeCodeAsync(clientId, secret, granted.Code!, granted.CodeVerifier);
        fresh.StatusCode.Should().Be(HttpStatusCode.OK, fresh.Body);
    }

    [Fact]
    public async Task Reactivate_RestoresOnlyClientsTheOrganizationDidNotSuspendItself()
    {
        Guid orgId = await OrganizationOwnedBySomeoneElseAsync("Archive Selective Restore Org");
        await ActAsEnrolledAsync(orgId, "admin");
        (string workingId, string workingSecret) = await RegisterServiceAccountAsync(orgId, "Working Worker");
        (string suspendedId, string suspendedSecret) = await RegisterServiceAccountAsync(orgId, "Suspended Worker");

        HttpResponseMessage suspend = await Client.PostAsync($"/identity/organizations/{orgId}/clients/{suspendedId}/suspend", null, TestContext.Current.CancellationToken);
        suspend.StatusCode.Should().Be(HttpStatusCode.OK, await suspend.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        (await ClientCredentialsAsync(workingId, workingSecret)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await Client.PostAsync($"/identity/organizations/{orgId}/archive", null, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        HttpResponseMessage refused = await ClientCredentialsAsync(workingId, workingSecret);
        refused.StatusCode.Should().Be(HttpStatusCode.Unauthorized,
            "an archived organization's service accounts get no tokens");
        (await refused.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("error").GetString()
            .Should().Be("invalid_client");

        (await Client.PostAsync($"/identity/organizations/{orgId}/reactivate", null, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await ClientCredentialsAsync(workingId, workingSecret)).StatusCode
            .Should().Be(HttpStatusCode.OK, "reactivation restores a client the organization never suspended");
        (await ClientCredentialsAsync(suspendedId, suspendedSecret)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized, "an individually suspended client stays suspended");
    }

    /// <summary>
    /// Adds an organization connection directly to the SSE registry, optionally associated with a client.
    /// </summary>
    private CancellationToken OpenRealtimeStreamAsync(Guid userId, Guid orgId, string? clientId)
    {
        SseConnectionManager connections = Factory.Services.GetRequiredService<SseConnectionManager>();
        string connectionId = $"archive-{Guid.NewGuid():N}";
        connections.AddConnection(connectionId, userId.ToString(), orgId, [], [], [], clientId);
        return connections.GetCancellationToken(connectionId);
    }
}
