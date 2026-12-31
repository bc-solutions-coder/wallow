using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Domain.Entities;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Fact]
    public async Task ExternalLoginCallback_WithNoExternalLoginInfo_RedirectsToLoginError()
    {
        _signInManager.GetExternalLoginInfoAsync(Arg.Any<string>())
            .Returns((ExternalLoginInfo?)null);

        IActionResult result = await _controller.ExternalLoginCallback("http://localhost:5002");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("login?error=external_login_failed");
    }

    [Fact]
    public async Task ExternalLoginCallback_WithExistingLinkedAccount_RedirectsToReturnUrl()
    {
        ClaimsIdentity claimsIdentity = new([new Claim(ClaimTypes.Email, "test@test.com")]);
        ClaimsPrincipal principal = new(claimsIdentity);
        ExternalLoginInfo loginInfo = new(principal, "Google", "key-123", "Google");
        _signInManager.GetExternalLoginInfoAsync(Arg.Any<string>()).Returns(loginInfo);
        _signInManager.ExternalLoginSignInAsync("Google", "key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _userManager.GetUserAsync(_controller.User)
            .Returns(WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System));
        _redirectUriValidator.IsAllowedAsync("http://app.test.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);

        IActionResult result = await _controller.ExternalLoginCallback("http://app.test.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("http://app.test.com");
    }

    [Fact]
    public async Task ExternalLoginCallback_WithNoEmailClaim_RedirectsToLoginError()
    {
        ClaimsIdentity claimsIdentity = new();
        ClaimsPrincipal principal = new(claimsIdentity);
        ExternalLoginInfo loginInfo = new(principal, "Google", "key-123", "Google");
        _signInManager.GetExternalLoginInfoAsync(Arg.Any<string>()).Returns(loginInfo);
        _signInManager.ExternalLoginSignInAsync("Google", "key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Failed);

        IActionResult result = await _controller.ExternalLoginCallback("http://app.test.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("login?error=external_login_failed");
    }

    [Fact]
    public async Task ExternalLoginCallback_WithExistingUserAndVerifiedEmail_LinksAndRedirects()
    {
        ClaimsIdentity claimsIdentity = new([
            new Claim(ClaimTypes.Email, "existing@test.com"),
            new Claim("email_verified", "true")
        ]);
        ClaimsPrincipal principal = new(claimsIdentity);
        ExternalLoginInfo loginInfo = new(principal, "Google", "key-123", "Google");
        _signInManager.GetExternalLoginInfoAsync(Arg.Any<string>()).Returns(loginInfo);
        _signInManager.ExternalLoginSignInAsync("Google", "key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        _redirectUriValidator.IsAllowedAsync("http://app.test.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);

        WallowUser existingUser = WallowUser.Create("Test", "User", "existing@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("existing@test.com").Returns(existingUser);
        _userManager.AddLoginAsync(existingUser, loginInfo).Returns(IdentityResult.Success);

        IActionResult result = await _controller.ExternalLoginCallback("http://app.test.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("http://app.test.com");
    }

    [Fact]
    public async Task ExternalLoginCallback_WithExistingUserButLinkFails_RedirectsToError()
    {
        ClaimsIdentity claimsIdentity = new([
            new Claim(ClaimTypes.Email, "existing@test.com"),
            new Claim("email_verified", "true")
        ]);
        ClaimsPrincipal principal = new(claimsIdentity);
        ExternalLoginInfo loginInfo = new(principal, "Google", "key-123", "Google");
        _signInManager.GetExternalLoginInfoAsync(Arg.Any<string>()).Returns(loginInfo);
        _signInManager.ExternalLoginSignInAsync("Google", "key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Failed);

        WallowUser existingUser = WallowUser.Create("Test", "User", "existing@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("existing@test.com").Returns(existingUser);
        _userManager.AddLoginAsync(existingUser, loginInfo)
            .Returns(IdentityResult.Failed(new IdentityError { Code = "Error" }));

        IActionResult result = await _controller.ExternalLoginCallback("http://app.test.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("login?error=external_login_failed");
    }

    [Fact]
    public async Task ExternalLoginCallback_WithNewUser_SetsCookieAndRedirectsToAcceptTerms()
    {
        ClaimsIdentity claimsIdentity = new([
            new Claim(ClaimTypes.Email, "new@test.com"),
            new Claim(ClaimTypes.GivenName, "Jane"),
            new Claim(ClaimTypes.Surname, "Doe"),
            new Claim("email_verified", "true")
        ]);
        ClaimsPrincipal principal = new(claimsIdentity);
        ExternalLoginInfo loginInfo = new(principal, "Google", "key-123", "Google");
        _signInManager.GetExternalLoginInfoAsync(Arg.Any<string>()).Returns(loginInfo);
        _signInManager.ExternalLoginSignInAsync("Google", "key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        _userManager.FindByEmailAsync("new@test.com").Returns((WallowUser?)null);

        IActionResult result = await _controller.ExternalLoginCallback("http://app.test.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("accept-terms");
        redirect.Url.Should().Contain("email=");
    }
}
