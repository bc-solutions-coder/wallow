using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerTests
{
    [Fact]
    public async Task SignOut_WithNoRedirectUri_RedirectsToLogout()
    {
        IActionResult result = await _controller.SignOut(null);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("logout?signed_out=true");
    }

    [Fact]
    public async Task SignOut_WithInvalidRedirectUri_RedirectsToError()
    {
        _redirectUriValidator.IsAllowedAsync("http://evil.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(false);

        IActionResult result = await _controller.SignOut("http://evil.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("error?reason=invalid_redirect_uri");
    }

    [Fact]
    public async Task SignOut_WithValidRedirectUri_RedirectsWithPostLogoutUri()
    {
        _redirectUriValidator.IsAllowedAsync("http://app.test.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);

        IActionResult result = await _controller.SignOut("http://app.test.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("signed_out=true");
        redirect.Url.Should().Contain("post_logout_redirect_uri=");
    }
}
