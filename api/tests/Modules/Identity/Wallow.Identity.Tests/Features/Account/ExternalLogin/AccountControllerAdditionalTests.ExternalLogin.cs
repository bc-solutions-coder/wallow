using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Fact]
    public async Task ExternalLogin_WithValidProviderAndReturnUrl_ReturnsChallengeResult()
    {
        _authSchemeProvider.GetSchemeAsync("Google")
            .Returns(new AuthenticationScheme("Google", "Google", typeof(IAuthenticationHandler)));
        _redirectUriValidator.IsAllowedAsync("http://app.test.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _signInManager.ConfigureExternalAuthenticationProperties("Google", Arg.Any<string>())
            .Returns(new AuthenticationProperties());

        IActionResult result = await _controller.ExternalLogin("Google", "http://app.test.com");

        result.Should().BeOfType<ChallengeResult>();
    }

    [Fact]
    public async Task ExternalLogin_WithEmptyReturnUrl_RedirectsToError()
    {
        _authSchemeProvider.GetSchemeAsync("Google")
            .Returns(new AuthenticationScheme("Google", "Google", typeof(IAuthenticationHandler)));

        IActionResult result = await _controller.ExternalLogin("Google", "");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("error?reason=invalid_redirect_uri");
    }
}
