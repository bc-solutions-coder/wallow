using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Api.Services;
using Wallow.Identity.IntegrationTests.OAuth2;
using Wallow.Shared.Infrastructure.Core.Auditing;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.OrganizationClients;

/// <summary>
/// Checks platform suspension separately from organization suspension, including reason visibility,
/// global-admin controls, token refusal, and SSE registry cancellation.
/// </summary>
[Trait("Category", "Integration")]
public class ClientPlatformSuspensionTests(WallowApiFactory factory) : OrganizationClientsTestBase(factory)
{
    private const string LoginScope = "openid offline_access";

    [Fact]
    public async Task PlatformSuspension_RefusesTheClientEverywhere_AndTheOrganizationCannotLiftIt()
    {
        Guid orgId = await OrganizationOwnedBySomeoneElseAsync("Platform Suspend Org");
        (Guid userId, string email) = await EnrollAndActAsync(orgId, "admin");
        (string clientId, string secret) = await RegisterApplicationAsync(orgId, "Platform Suspend App");
        TokenOutcome tokens = await SignInThroughAsync(email, clientId, secret);
        await HarnessTokenShouldBeAliveAsync(
            tokens.AccessToken!, "the token is alive until the platform suspends the client");
        CancellationToken stream = OpenRealtimeStreamAsync(userId, orgId, clientId);

        Guid operatorId = await ActAsGlobalAdminAsync();
        HttpResponseMessage placed = await Client.PostAsJsonAsync($"/identity/organizations/{orgId}/clients/{clientId}/platform-suspension", new { reason = "Terms of service violation" }, cancellationToken: TestContext.Current.CancellationToken);
        placed.StatusCode.Should().Be(HttpStatusCode.OK, await placed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        JsonElement suspended = await placed.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        suspended.GetProperty("platformSuspensionReason").GetString().Should().Be("Terms of service violation");
        suspended.GetProperty("status").GetString().Should().Be(
            "active", "the platform's axis is separate from the organization's own status");

        AuthorizeOutcome refused = await Harness.AuthorizeAsync(clientId, LoginScope);
        refused.Error.Should().Be("client_suspended_by_platform");
        refused.Location!.OriginalString.Should().Contain("/error?");
        await HarnessTokenShouldDieAsync(tokens.AccessToken!, "a platform-suspended client's tokens are dead");
        TokenOutcome refresh = await Harness.RefreshAsync(clientId, secret, tokens.RefreshToken!);
        refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized, refresh.Body);
        refresh.Error.Should().Be("invalid_client");
        stream.IsCancellationRequested.Should().BeTrue("a platform-suspended client's realtime stream is hung up");

        // Organization administrators can read the reason but cannot lift platform suspension.
        await ActAsEnrolledAsync(orgId, "admin");
        JsonElement seen = await GetClientAsync(orgId, clientId);
        seen.GetProperty("platformSuspensionReason").GetString().Should().Be("Terms of service violation");
        seen.GetProperty("platformSuspendedAt").ValueKind.Should().NotBe(JsonValueKind.Null);
        (await Client.PostAsync($"/identity/organizations/{orgId}/clients/{clientId}/reinstate", null, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Client.PostAsJsonAsync($"/identity/organizations/{orgId}/clients/{clientId}/platform-suspension", new { reason = "not mine to place" }, cancellationToken: TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Client.DeleteAsync($"/identity/organizations/{orgId}/clients/{clientId}/platform-suspension", TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        Guid liftingOperatorId = await ActAsGlobalAdminAsync();
        HttpResponseMessage lifted = await Client.DeleteAsync($"/identity/organizations/{orgId}/clients/{clientId}/platform-suspension", TestContext.Current.CancellationToken);
        lifted.StatusCode.Should().Be(HttpStatusCode.OK, await lifted.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        JsonElement reinstated = await lifted.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken);
        reinstated.GetProperty("platformSuspensionReason").ValueKind.Should().Be(JsonValueKind.Null);

        AuthorizeOutcome again = await Harness.AuthorizeAsync(clientId, LoginScope);
        again.ConsentToken.Should().BeNull("the consent granted before the suspension is still on file");
        again.Code.Should().NotBeNullOrEmpty(again.Body);
        (await Harness.ExchangeCodeAsync(clientId, secret, again.Code!, again.CodeVerifier)).StatusCode
            .Should().Be(HttpStatusCode.OK);

        AuthAuditEntry placedRow = await AuditRowAsync("ClientSuspendedByPlatform", clientId);
        placedRow.ActorId.Should().Be(operatorId);
        placedRow.TenantId.Should().Be(orgId);
        placedRow.Reason.Should().Be("Terms of service violation");
        AuthAuditEntry liftedRow = await AuditRowAsync("ClientReinstatedByPlatform", clientId);
        liftedRow.ActorId.Should().Be(liftingOperatorId);
        liftedRow.Reason.Should().BeNull("lifting needs no justification on the record; the placement carries it");
    }

    [Fact]
    public async Task PlatformSuspension_RequiresAGlobalAdmin_AReason_AndRefusesARepeat()
    {
        Guid orgId = await OrganizationOwnedBySomeoneElseAsync("Platform Suspend Rules Org");
        await ActAsEnrolledAsync(orgId, "admin");
        (string clientId, string secret) = await RegisterServiceAccountAsync(orgId, "Platform Suspend Worker");

        await ActAsGlobalAdminAsync();
        (await Client.DeleteAsync($"/identity/organizations/{orgId}/clients/{clientId}/platform-suspension", TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, "there is no suspension to lift");
        (await Client.PostAsJsonAsync($"/identity/organizations/{orgId}/clients/{clientId}/platform-suspension", new { reason = " " }, cancellationToken: TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, "a platform suspension carries its reason");

        (await Client.PostAsJsonAsync($"/identity/organizations/{orgId}/clients/{clientId}/platform-suspension", new { reason = "Abuse report" }, cancellationToken: TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await Client.PostAsJsonAsync($"/identity/organizations/{orgId}/clients/{clientId}/platform-suspension", new { reason = "Abuse report again" }, cancellationToken: TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, "one suspension is already in force");

        HttpResponseMessage refusedToken = await ClientCredentialsAsync(clientId, secret);
        refusedToken.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await refusedToken.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: TestContext.Current.CancellationToken)).GetProperty("error").GetString()
            .Should().Be("invalid_client");
    }

    private CancellationToken OpenRealtimeStreamAsync(Guid userId, Guid orgId, string clientId)
    {
        SseConnectionManager connections = Factory.Services.GetRequiredService<SseConnectionManager>();
        string connectionId = $"platform-{Guid.NewGuid():N}";
        connections.AddConnection(connectionId, userId.ToString(), orgId, [], [], [], clientId);
        return connections.GetCancellationToken(connectionId);
    }
}
