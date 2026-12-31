using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerExternalLoginTests
{
    [Theory]
    [InlineData(false, true, false, "challenge")]
    [InlineData(true, true, false, "challenge")]
    [InlineData(false, false, false, "enroll")]
    [InlineData(true, false, false, "enroll")]
    [InlineData(false, true, true, null)]
    [InlineData(true, true, true, null)]
    [InlineData(false, false, true, null)]
    [InlineData(true, false, true, null)]
    public async Task LinkingAnExistingAccountPreservesItsMfaRequirements(
        bool acceptedTerms, bool enrolled, bool exemptOrInGrace, string? expectedRoute)
    {
        const string destination = "https://client.test/callback";
        WallowUser user = CreateTestUser(mfaEnabled: enrolled);
        _userManager.FindByEmailAsync(user.Email!).Returns(user);
        _userManager.AddLoginAsync(user, Arg.Any<UserLoginInfo>()).Returns(IdentityResult.Success);
        _redirectUriValidator.IsAllowedAsync(destination, "my-client", Arg.Any<CancellationToken>()).Returns(true);
        _mfaExemptionChecker.IsExemptAsync(user, Arg.Any<CancellationToken>()).Returns(exemptOrInGrace);
        _orgMfaPolicyService.CheckAsync(user.Id, Arg.Any<CancellationToken>())
            .Returns(new OrgMfaPolicyResult(RequiresMfa: true, IsInGracePeriod: exemptOrInGrace));

        IActionResult result;
        if (acceptedTerms)
        {
            // The account appeared while the provider's verified details were held for terms acceptance.
            IDataProtector protector = new EphemeralDataProtectionProvider().CreateProtector("ExternalLogin");
            _dataProtectionProvider.CreateProtector("ExternalLogin").Returns(protector);
            string state = protector.Protect("""
                {"LoginProvider":"Google","ProviderKey":"provider-key-123","Email":"test@example.com","FirstName":"Test","LastName":"User","EmailVerified":true}
                """);
            _controller.HttpContext.Request.Headers.Append("Cookie", $"ExternalLoginState={state}");
            result = await _controller.CompleteExternalRegistration(true, destination, "my-client");
            _controller.Response.Headers.SetCookie.ToString().Should().Contain("ExternalLoginState=");
        }
        else
        {
            SetupExternalLoginInfo();
            _signInManager.ExternalLoginSignInAsync("Google", "provider-key-123", false, true)
                .Returns(Microsoft.AspNetCore.Identity.SignInResult.Failed);
            result = await _controller.ExternalLoginCallback(destination, "my-client");
        }

        await _userManager.Received(1).AddLoginAsync(user, Arg.Any<UserLoginInfo>());
        bool partial = expectedRoute is not null;
        await _signInManager.Received(partial ? 0 : 1).SignInAsync(user, false, null);
        await _authenticationService.Received(partial ? 1 : 0)
            .SignOutAsync(_controller.HttpContext, IdentityConstants.ApplicationScheme, null);
        await _mfaPartialAuthService.Received(partial ? 1 : 0).IssuePartialCookieAsync(
            Arg.Is<MfaPartialAuthPayload>(payload => payload.UserId == user.Id.ToString() &&
                payload.AuthMethod == "external:Google" && !payload.RememberMe), Arg.Any<CancellationToken>());
        string? target = result.Should().BeOfType<RedirectResult>().Subject.Url;
        target.Should().Be(partial
            ? $"http://localhost:5002/mfa/{expectedRoute}?returnUrl={Uri.EscapeDataString(destination)}&client_id=my-client"
            : destination);
    }
}
