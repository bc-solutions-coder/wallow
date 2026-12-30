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
    public async Task CompleteExternalRegistration_WithoutAcceptedTerms_RedirectsToAcceptTerms()
    {
        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: false,
            returnUrl: "http://localhost:5002");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("accept-terms?error=terms_required");
    }

    [Fact]
    public async Task CompleteExternalRegistration_WithNoCookie_RedirectsToSessionExpired()
    {
        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: true,
            returnUrl: "http://localhost:5002");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("error=session_expired");
    }

    [Fact]
    public async Task CompleteExternalRegistration_WhenNewUserInMfaRequiredOrg_SetsMfaGraceDeadline()
    {

        IDataProtector protector = new EphemeralDataProtectionProvider().CreateProtector("ExternalLogin");
        _dataProtectionProvider.CreateProtector("ExternalLogin").Returns(protector);
        string cookieData = """
            {"LoginProvider":"Google","ProviderKey":"provider-key-123","Email":"newuser@example.com","FirstName":"New","LastName":"User","EmailVerified":true}
            """;
        string cookieValue = protector.Protect(cookieData);


        _controller.ControllerContext.HttpContext.Request.Headers.Append("Cookie", $"ExternalLoginState={cookieValue}");


        _userManager.FindByEmailAsync("newuser@example.com").Returns((WallowUser?)null);


        _userManager.CreateAsync(Arg.Any<WallowUser>())
            .Returns(IdentityResult.Success);
        _userManager.GenerateEmailConfirmationTokenAsync(Arg.Any<WallowUser>())
            .Returns("confirm-token");
        _userManager.ConfirmEmailAsync(Arg.Any<WallowUser>(), "confirm-token")
            .Returns(IdentityResult.Success);
        _userManager.AddLoginAsync(Arg.Any<WallowUser>(), Arg.Any<UserLoginInfo>())
            .Returns(IdentityResult.Success);

        _redirectUriValidator.IsAllowedAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(true);


        _orgMfaPolicyService.CheckAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new OrgMfaPolicyResult(RequiresMfa: true, IsInGracePeriod: true));

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: true,
            returnUrl: "http://localhost:5002");


        await _userManager.Received().UpdateAsync(Arg.Is<WallowUser>(u =>
            u.MfaGraceDeadline != null && u.MfaGraceDeadline > DateTimeOffset.UtcNow));
    }
}
