using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerClientScopedRedirectTests
{
    [Fact]
    public async Task SignOut_ValidatesPostLogoutRedirectUriAgainstRequestClientId()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);

        IActionResult result = await _controller.SignOut(ClientAUrl, ClientId);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("post_logout_redirect_uri=");
    }

    [Fact]
    public async Task SignOut_PassesRequestClientIdToRedirectValidator()
    {
        AllowOnlyForClient(ClientAUrl, ClientId);

        await _controller.SignOut(ClientAUrl, ClientId);

        await _redirectUriValidator.Received(1)
            .IsAllowedAsync(ClientAUrl, ClientId, Arg.Any<CancellationToken>());
    }
}
