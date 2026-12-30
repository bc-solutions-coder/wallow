using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerExternalLoginClientIdFlowTests
{
    [Fact]
    public async Task ExternalLogin_StashesRequestClientIdInChallengeProperties()
    {
        SetupRegisteredProvider();
        SetupExternalAuthenticationProperties();
        AllowEveryReturnUrl();

        IActionResult result = await _controller.ExternalLogin(Provider, ClientAUrl, ClientId);

        ChallengeResult challenge = result.Should().BeOfType<ChallengeResult>().Subject;
        challenge.Properties.Should().NotBeNull();
        challenge.Properties!.Items.Should().ContainKey(ClientIdItemKey)
            .WhoseValue.Should().Be(ClientId);
    }

    /// <summary>
    /// Omit the challenge property when no client ID was supplied.
    /// </summary>
    [Fact]
    public async Task ExternalLogin_WithoutClientId_StashesNothingInChallengeProperties()
    {
        SetupRegisteredProvider();
        SetupExternalAuthenticationProperties();
        AllowEveryReturnUrl();

        IActionResult result = await _controller.ExternalLogin(Provider, ClientAUrl, clientId: null);

        ChallengeResult challenge = result.Should().BeOfType<ChallengeResult>().Subject;
        challenge.Properties.Should().NotBeNull();
        challenge.Properties!.Items.Should().NotContainKey(ClientIdItemKey);
    }

    /// <summary>
    /// Keep the client ID in challenge properties so it does not alter the provider callback URL.
    /// </summary>
    [Fact]
    public async Task ExternalLogin_DoesNotAddClientIdToTheProviderCallbackUrl()
    {
        SetupRegisteredProvider();
        SetupExternalAuthenticationProperties();
        AllowEveryReturnUrl();

        await _controller.ExternalLogin(Provider, ClientAUrl, ClientId);

        _callbackUrlContext.Should().NotBeNull();
        RouteValueDictionary routeValues = new(_callbackUrlContext!.Values);
        routeValues.Should().ContainKey("returnUrl");
        routeValues.Should().NotContainKey("clientId");
        routeValues.Should().NotContainKey(ClientIdItemKey);
    }
}
