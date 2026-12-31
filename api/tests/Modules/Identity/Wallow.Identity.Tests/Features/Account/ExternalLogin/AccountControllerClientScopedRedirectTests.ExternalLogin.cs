using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerClientScopedRedirectTests
{
    [Fact]
    public async Task ExternalLogin_ValidatesReturnUrlAgainstRequestClientId()
    {
        SetupRegisteredProvider();
        AllowOnlyForClient(ClientAUrl, ClientId);

        IActionResult result = await _controller.ExternalLogin("Google", ClientAUrl, ClientId);

        result.Should().BeOfType<ChallengeResult>();
    }

    [Fact]
    public async Task ExternalLogin_PassesRequestClientIdToRedirectValidator()
    {
        SetupRegisteredProvider();
        AllowOnlyForClient(ClientAUrl, ClientId);

        await _controller.ExternalLogin("Google", ClientAUrl, ClientId);

        await _redirectUriValidator.Received(1)
            .IsAllowedAsync(ClientAUrl, ClientId, Arg.Any<CancellationToken>());
    }
}
