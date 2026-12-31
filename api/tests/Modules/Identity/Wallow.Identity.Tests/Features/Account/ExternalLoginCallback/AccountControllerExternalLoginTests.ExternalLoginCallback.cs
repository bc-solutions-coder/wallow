using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerExternalLoginTests
{
    [Theory]
    [InlineData("test@example.com")]
    [InlineData("changed@example.com")]
    [InlineData(null)]
    public async Task ExternalLoginCallback_UsesSignedInAccountForMfaRegardlessOfProviderEmail(string? providerEmail)
    {
        WallowUser user = CreateTestUser(mfaEnabled: true);
        SetupExternalLoginInfo(email: providerEmail);

        _signInManager.ExternalLoginSignInAsync("Google", "provider-key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], IdentityConstants.ApplicationScheme));
        _userManager.GetUserAsync(_controller.User).Returns(user);
        _redirectUriValidator.IsAllowedAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(true);
        _mfaExemptionChecker.IsExemptAsync(user, Arg.Any<CancellationToken>()).Returns(false);

        IActionResult result = await _controller.ExternalLoginCallback("http://localhost:5002");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("http://localhost:5002/mfa/challenge?returnUrl=http%3A%2F%2Flocalhost%3A5002");

        await _userManager.DidNotReceive().FindByEmailAsync(Arg.Any<string>());
        await _authenticationService.Received(1)
            .SignOutAsync(_controller.HttpContext, IdentityConstants.ApplicationScheme, null);
        await _mfaPartialAuthService.Received(1).IssuePartialCookieAsync(
            Arg.Is<MfaPartialAuthPayload>(p =>
                p.UserId == user.Id.ToString() &&
                p.Email == "test@example.com" &&
                p.AuthMethod == "external:Google"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExternalLoginCallback_MissingLocalPrincipalClearsApplicationCookie()
    {
        SetupExternalLoginInfo();
        _signInManager.ExternalLoginSignInAsync("Google", "provider-key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _userManager.GetUserAsync(_controller.User).Returns((WallowUser?)null);

        IActionResult result = await _controller.ExternalLoginCallback("http://localhost:5002");

        result.Should().BeOfType<RedirectResult>().Which.Url.Should().Be("http://localhost:5002/login?error=external_login_failed");
        await _authenticationService.Received(1)
            .SignOutAsync(_controller.HttpContext, IdentityConstants.ApplicationScheme, null);
        await _userManager.DidNotReceive().FindByEmailAsync(Arg.Any<string>());
        await _mfaPartialAuthService.DidNotReceive().IssuePartialCookieAsync(
            Arg.Any<MfaPartialAuthPayload>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExternalLoginCallback_FailedMfaCheckClearsApplicationCookie()
    {
        WallowUser user = CreateTestUser(mfaEnabled: true);
        SetupExternalLoginInfo();
        _signInManager.ExternalLoginSignInAsync("Google", "provider-key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _userManager.GetUserAsync(_controller.User).Returns(user);
        _mfaExemptionChecker.IsExemptAsync(user, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<bool>(new InvalidOperationException("MFA check failed")));

        Func<Task> callback = () => _controller.ExternalLoginCallback("http://localhost:5002");

        await callback.Should().ThrowAsync<InvalidOperationException>().WithMessage("MFA check failed");
        await _authenticationService.Received(1)
            .SignOutAsync(_controller.HttpContext, IdentityConstants.ApplicationScheme, null);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    public async Task ExternalLoginCallback_NoRequirementGraceOrExemptionKeepsTheLinkedSession(
        bool enrolledAndExempt, bool required, bool inGrace)
    {
        WallowUser user = CreateTestUser(mfaEnabled: enrolledAndExempt);
        SetupExternalLoginInfo(email: null);

        _signInManager.ExternalLoginSignInAsync("Google", "provider-key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _userManager.GetUserAsync(_controller.User).Returns(user);
        _mfaExemptionChecker.IsExemptAsync(user, Arg.Any<CancellationToken>()).Returns(enrolledAndExempt);
        _redirectUriValidator.IsAllowedAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(true);
        _orgMfaPolicyService.CheckAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(new OrgMfaPolicyResult(required, inGrace));

        IActionResult result = await _controller.ExternalLoginCallback("http://localhost:5002");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("http://localhost:5002");
        await _authenticationService.DidNotReceive()
            .SignOutAsync(_controller.HttpContext, IdentityConstants.ApplicationScheme, null);
        await _mfaPartialAuthService.DidNotReceive().IssuePartialCookieAsync(
            Arg.Any<MfaPartialAuthPayload>(), Arg.Any<CancellationToken>());
    }
}
