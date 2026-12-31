using System.Net;
using Wallow.Tests.Common.Factories;

namespace Wallow.Identity.IntegrationTests.TestSupport;

public sealed class DevelopmentRouteTests(WallowApiFactory factory) : IdentityIntegrationTestBase(factory)
{
    [Fact]
    public async Task TheAuthenticatedNonDevelopmentHostRefusesTestOrganizationCreation()
    {
        using HttpResponseMessage response = await Client.PostAsJsonAsync(
            "/v1/identity/test/isolated-org", new { requireMfa = true }, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
