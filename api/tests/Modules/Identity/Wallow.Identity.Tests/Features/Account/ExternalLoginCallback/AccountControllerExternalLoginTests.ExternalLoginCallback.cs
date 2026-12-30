using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerExternalLoginTests
{
    [Fact]
    public async Task ExternalLoginCallback_WhenUserHasMfaEnabled_RedirectsToMfaChallengeAndIssuesPartialCookie()
    {
        WallowUser user = CreateTestUser(mfaEnabled: true);
        SetupExternalLoginInfo("Google", "test@example.com");

        _signInManager.ExternalLoginSignInAsync("Google", "provider-key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _userManager.FindByEmailAsync("test@example.com").Returns(user);
        _redirectUriValidator.IsAllowedAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(true);
        _mfaExemptionChecker.IsExemptAsync(user, Arg.Any<CancellationToken>()).Returns(false);

        IActionResult result = await _controller.ExternalLoginCallback("http://localhost:5002");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("/mfa/challenge");

        await _mfaPartialAuthService.Received(1).IssuePartialCookieAsync(
            Arg.Is<MfaPartialAuthPayload>(p =>
                p.UserId == user.Id.ToString() &&
                p.Email == "test@example.com" &&
                p.AuthMethod.StartsWith("external:")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExternalLoginCallback_WhenUserHasMfaDisabledAndOrgDoesNotRequireMfa_RedirectsNormally()
    {
        WallowUser user = CreateTestUser(mfaEnabled: false);
        SetupExternalLoginInfo("Google", "test@example.com");

        _signInManager.ExternalLoginSignInAsync("Google", "provider-key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _userManager.FindByEmailAsync("test@example.com").Returns(user);
        _redirectUriValidator.IsAllowedAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(true);
        _orgMfaPolicyService.CheckAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(new OrgMfaPolicyResult(false, false));

        IActionResult result = await _controller.ExternalLoginCallback("http://localhost:5002");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("http://localhost:5002");
        redirect.Url.Should().NotContain("/mfa/challenge");

        await _mfaPartialAuthService.DidNotReceive().IssuePartialCookieAsync(
            Arg.Any<MfaPartialAuthPayload>(), Arg.Any<CancellationToken>());
    }
}
