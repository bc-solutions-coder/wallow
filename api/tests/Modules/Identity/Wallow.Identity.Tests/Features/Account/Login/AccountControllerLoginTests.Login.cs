using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wolverine;
using AccountLoginRequest = Wallow.Identity.Api.Contracts.Requests.AccountLoginRequest;
using MfaVerifyRequest = Wallow.Identity.Api.Contracts.Requests.MfaVerifyRequest;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerLoginTests
{
    [Fact]
    public async Task Login_WhenMfaEnabledAndNotExempt_ReturnsMfaRequiredAndIssuesPartialCookie()
    {
        WallowUser user = CreateTestUser(mfaEnabled: true);
        _userManager.FindByEmailAsync(TestEmail).Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, TestPassword, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _mfaExemptionChecker.IsExemptAsync(user, Arg.Any<CancellationToken>()).Returns(false);
        _orgMfaPolicyService.CheckAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(new OrgMfaPolicyResult(false, false));

        IActionResult result = await _controller.Login(
            new AccountLoginRequest(TestEmail, TestPassword, false), CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("\"mfaRequired\":true");
        json.Should().NotContain("challengeToken");

        await _mfaPartialAuthService.Received(1).IssuePartialCookieAsync(
            Arg.Is<MfaPartialAuthPayload>(p =>
                p.UserId == user.Id.ToString() &&
                p.Email == TestEmail),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Login_WhenMfaDisabled_ReturnsSucceeded()
    {
        WallowUser user = CreateTestUser(mfaEnabled: false);
        _userManager.FindByEmailAsync(TestEmail).Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, TestPassword, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _orgMfaPolicyService.CheckAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(new OrgMfaPolicyResult(false, false));

        IActionResult result = await _controller.Login(
            new AccountLoginRequest(TestEmail, TestPassword, false), CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("\"succeeded\":true");
    }

    [Fact]
    public async Task Login_WhenOrgRequiresMfaAndGraceActive_ReturnsMfaEnrollmentRequired()
    {
        WallowUser user = CreateTestUser(mfaEnabled: false);
        _userManager.FindByEmailAsync(TestEmail).Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, TestPassword, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _orgMfaPolicyService.CheckAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(new OrgMfaPolicyResult(RequiresMfa: true, IsInGracePeriod: true));

        IActionResult result = await _controller.Login(
            new AccountLoginRequest(TestEmail, TestPassword, false), CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("\"mfaEnrollmentRequired\":true");
    }

    [Fact]
    public async Task Login_WhenOrgRequiresMfaAndGraceExpired_ReturnsMfaEnrollmentRequiredWithPartialCookie()
    {
        WallowUser user = CreateTestUser(mfaEnabled: false);
        _userManager.FindByEmailAsync(TestEmail).Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, TestPassword, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _orgMfaPolicyService.CheckAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(new OrgMfaPolicyResult(RequiresMfa: true, IsInGracePeriod: false));

        IActionResult result = await _controller.Login(
            new AccountLoginRequest(TestEmail, TestPassword, false), CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("\"mfaEnrollmentRequired\":true");
        json.Should().Contain("\"succeeded\":false");

        await _mfaPartialAuthService.Received(1).IssuePartialCookieAsync(
            Arg.Is<MfaPartialAuthPayload>(p => p.UserId == user.Id.ToString()),
            Arg.Any<CancellationToken>());
    }
}
