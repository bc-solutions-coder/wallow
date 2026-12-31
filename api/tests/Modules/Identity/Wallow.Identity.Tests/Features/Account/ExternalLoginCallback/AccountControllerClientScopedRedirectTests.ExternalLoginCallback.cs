using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerClientScopedRedirectTests
{
    [Fact]
    public async Task ExternalLoginCallback_ValidatesReturnUrlAgainstRequestClientId()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);
        SetupExternalLoginInfo();

        IActionResult result = await _controller.ExternalLoginCallback(ClientAUrl, ClientId);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be(ClientAUrl);
    }

    [Fact]
    public async Task ExternalLoginCallback_PassesRequestClientIdToRedirectValidator()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);
        SetupExternalLoginInfo();

        await _controller.ExternalLoginCallback(ClientAUrl, ClientId);

        await _redirectUriValidator.Received(1)
            .IsAllowedAsync(ClientAUrl, ClientId, Arg.Any<CancellationToken>());
    }
}
