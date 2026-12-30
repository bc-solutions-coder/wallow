using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Results;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Fact]
    public async Task CompleteExternalRegistration_WithValidReturnUrlValidation_UsesReturnUrl()
    {
        _redirectUriValidator.IsAllowedAsync("http://app.test.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: false,
            returnUrl: "http://app.test.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("accept-terms?error=terms_required");
        redirect.Url.Should().Contain(Uri.EscapeDataString("http://app.test.com"));
    }

    [Fact]
    public async Task CompleteExternalRegistration_WithInvalidReturnUrl_FallsBackToAuthUrl()
    {
        _redirectUriValidator.IsAllowedAsync("http://evil.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(false);

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: false,
            returnUrl: "http://evil.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("accept-terms?error=terms_required");
        redirect.Url.Should().Contain(Uri.EscapeDataString("http://localhost:5002"));
    }

    [Fact]
    public async Task CompleteExternalRegistration_WithEmptyReturnUrl_FallsBackToAuthUrl()
    {
        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: false,
            returnUrl: "");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("accept-terms?error=terms_required");
    }

    [Fact]
    public async Task CompleteExternalRegistration_WithAcceptedTermsButNoCookie_RedirectsToSessionExpired()
    {
        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: true,
            returnUrl: "http://localhost:5002");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("error=session_expired");
    }

    [Fact]
    public async Task CompleteExternalRegistration_WithCorruptedCookie_RedirectsToSessionExpired()
    {
        DefaultHttpContext httpContext = CreateHttpContextWithAuth();
        httpContext.Request.Headers.Append("Cookie", "ExternalLoginState=corrupted-value");
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: true,
            returnUrl: "http://localhost:5002");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("error=session_expired");
    }

    [Theory]
    [InlineData("only|three|parts")]
    [InlineData("Google|key-123|existing@test.com|Jane|Doe|True|Smith|False")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"LoginProvider\":\"Google\",\"ProviderKey\":\"key\",\"Email\":\"user@test.com\",\"FirstName\":\"Jane\",\"LastName\":\"Doe\"}")]
    [InlineData("{\"LoginProvider\":\"Google\",\"ProviderKey\":\"key\",\"Email\":null,\"FirstName\":\"Jane\",\"LastName\":\"Doe\",\"EmailVerified\":true}")]
    public async Task CompleteExternalRegistration_WithMalformedOrLegacyPayload_RedirectsToSessionExpired(string payload)
    {
        // Protection succeeds, but the payload lacks required fields.
        IDataProtector protector = _dataProtectionProvider.CreateProtector("ExternalLogin");
        string shortData = protector.Protect(payload);

        DefaultHttpContext httpContext = CreateHttpContextWithAuth();
        httpContext.Request.Headers.Append("Cookie", $"ExternalLoginState={Uri.EscapeDataString(shortData)}");
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: true,
            returnUrl: "http://localhost:5002");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("error=session_expired");
    }

    [Fact]
    public async Task CompleteExternalRegistration_WithValidCookieAndExistingUser_LinksAndRedirects()
    {
        IDataProtector protector = _dataProtectionProvider.CreateProtector("ExternalLogin");
        string cookieValue = ProtectExternalLoginState(protector, "existing@test.com", true);

        DefaultHttpContext httpContext = CreateHttpContextWithAuth();
        httpContext.Request.Headers.Append("Cookie", $"ExternalLoginState={Uri.EscapeDataString(cookieValue)}");
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };

        _redirectUriValidator.IsAllowedAsync("http://app.test.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);

        WallowUser existingUser = WallowUser.Create("Jane", "Doe", "existing@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("existing@test.com").Returns(existingUser);
        _userManager.AddLoginAsync(existingUser, Arg.Any<UserLoginInfo>()).Returns(IdentityResult.Success);

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: true,
            returnUrl: "http://app.test.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("http://app.test.com");
        await _signInManager.Received(1).SignInAsync(existingUser, false, null);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task CompleteExternalRegistration_WithUnverifiedEmailOrFailedLink_DoesNotSignIn(
        bool emailVerified, bool linkSucceeds)
    {
        IDataProtector protector = _dataProtectionProvider.CreateProtector("ExternalLogin");
        string cookieValue = ProtectExternalLoginState(protector, "existing@test.com", emailVerified);
        DefaultHttpContext httpContext = CreateHttpContextWithAuth();
        httpContext.Request.Headers.Append("Cookie", $"ExternalLoginState={Uri.EscapeDataString(cookieValue)}");
        _controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        _redirectUriValidator.IsAllowedAsync("http://app.test.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);
        WallowUser existingUser = WallowUser.Create("Jane", "Doe", "existing@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("existing@test.com").Returns(existingUser);
        _userManager.AddLoginAsync(existingUser, Arg.Any<UserLoginInfo>()).Returns(
            linkSucceeds ? IdentityResult.Success : IdentityResult.Failed(new IdentityError { Code = "LoginAlreadyAssociated" }));

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: true, returnUrl: "http://app.test.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("http://localhost:5002/login?error=external_login_failed");
        await _signInManager.DidNotReceive().SignInAsync(existingUser, Arg.Any<bool>(), Arg.Any<string?>());
        if (!emailVerified)
        {
            await _userManager.DidNotReceive().AddLoginAsync(existingUser, Arg.Any<UserLoginInfo>());
        }
        httpContext.Response.Headers.SetCookie.ToString().Should().Contain("ExternalLoginState=;");
    }

    [Fact]
    public async Task CompleteExternalRegistration_WithValidCookieAndNewUser_CreatesUserAndRedirects()
    {
        IDataProtector protector = _dataProtectionProvider.CreateProtector("ExternalLogin");
        string cookieValue = ProtectExternalLoginState(protector, "new@test.com", true);

        DefaultHttpContext httpContext = CreateHttpContextWithAuth();
        httpContext.Request.Headers.Append("Cookie", $"ExternalLoginState={Uri.EscapeDataString(cookieValue)}");
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };

        _redirectUriValidator.IsAllowedAsync("http://app.test.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _userManager.FindByEmailAsync("new@test.com").Returns((WallowUser?)null);
        _userManager.CreateAsync(Arg.Any<WallowUser>()).Returns(IdentityResult.Success);
        _userManager.GenerateEmailConfirmationTokenAsync(Arg.Any<WallowUser>()).Returns("token");
        _userManager.ConfirmEmailAsync(Arg.Any<WallowUser>(), "token").Returns(IdentityResult.Success);
        _userManager.AddLoginAsync(Arg.Any<WallowUser>(), Arg.Any<UserLoginInfo>()).Returns(IdentityResult.Success);

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: true,
            returnUrl: "http://app.test.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("http://app.test.com");
    }

    [Fact]
    public async Task CompleteExternalRegistration_WithNewUserCreateFails_RedirectsToError()
    {
        IDataProtector protector = _dataProtectionProvider.CreateProtector("ExternalLogin");
        string cookieValue = ProtectExternalLoginState(protector, "new@test.com", false);

        DefaultHttpContext httpContext = CreateHttpContextWithAuth();
        httpContext.Request.Headers.Append("Cookie", $"ExternalLoginState={Uri.EscapeDataString(cookieValue)}");
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };

        _userManager.FindByEmailAsync("new@test.com").Returns((WallowUser?)null);
        _userManager.CreateAsync(Arg.Any<WallowUser>())
            .Returns(IdentityResult.Failed(new IdentityError { Code = "Error", Description = "Create failed" }));

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: true,
            returnUrl: "http://app.test.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("login?error=external_login_failed");
    }

    [Fact]
    public async Task CompleteExternalRegistration_WithNewUserAddLoginFails_RedirectsToError()
    {
        IDataProtector protector = _dataProtectionProvider.CreateProtector("ExternalLogin");
        string cookieValue = ProtectExternalLoginState(protector, "new@test.com", false);

        DefaultHttpContext httpContext = CreateHttpContextWithAuth();
        httpContext.Request.Headers.Append("Cookie", $"ExternalLoginState={Uri.EscapeDataString(cookieValue)}");
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };

        _userManager.FindByEmailAsync("new@test.com").Returns((WallowUser?)null);
        _userManager.CreateAsync(Arg.Any<WallowUser>()).Returns(IdentityResult.Success);
        _userManager.AddLoginAsync(Arg.Any<WallowUser>(), Arg.Any<UserLoginInfo>())
            .Returns(IdentityResult.Failed(new IdentityError { Code = "Error" }));

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: true,
            returnUrl: "http://app.test.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Contain("login?error=external_login_failed");
    }

    [Fact]
    public async Task CompleteExternalRegistration_WithUnverifiedEmail_SendsVerificationEmail()
    {
        IDataProtector protector = _dataProtectionProvider.CreateProtector("ExternalLogin");
        string cookieValue = ProtectExternalLoginState(protector, "new@test.com", false);

        DefaultHttpContext httpContext = CreateHttpContextWithAuth();
        httpContext.Request.Headers.Append("Cookie", $"ExternalLoginState={Uri.EscapeDataString(cookieValue)}");
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };

        _redirectUriValidator.IsAllowedAsync("http://app.test.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _userManager.FindByEmailAsync("new@test.com").Returns((WallowUser?)null);
        _userManager.CreateAsync(Arg.Any<WallowUser>()).Returns(IdentityResult.Success);
        _userManager.AddLoginAsync(Arg.Any<WallowUser>(), Arg.Any<UserLoginInfo>()).Returns(IdentityResult.Success);
        _userManager.GenerateEmailConfirmationTokenAsync(Arg.Any<WallowUser>()).Returns("verify-token");

        IActionResult result = await _controller.CompleteExternalRegistration(
            acceptedTerms: true,
            returnUrl: "http://app.test.com");

        result.Should().BeOfType<RedirectResult>();
        await _userManager.Received(1).GenerateEmailConfirmationTokenAsync(Arg.Any<WallowUser>());
        await _userManager.DidNotReceive().ConfirmEmailAsync(Arg.Any<WallowUser>(), Arg.Any<string>());
    }
}
