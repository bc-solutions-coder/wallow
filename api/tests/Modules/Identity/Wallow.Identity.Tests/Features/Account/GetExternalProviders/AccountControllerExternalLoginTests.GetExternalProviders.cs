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
    public async Task GetExternalProviders_ReturnsOnlySignInManagerExternalSchemes()
    {
        List<AuthenticationScheme> schemes = new()
        {
            new AuthenticationScheme("TestProvider", "Test Provider", typeof(IAuthenticationHandler))
        };
        _signInManager.GetExternalAuthenticationSchemesAsync()
            .Returns(schemes);

        IActionResult result = await _controller.GetExternalProviders();

        OkObjectResult okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        List<string> providers = okResult.Value.Should().BeOfType<List<string>>().Subject;
        providers.Should().ContainSingle().Which.Should().Be("TestProvider");
    }

    [Fact]
    public async Task GetExternalProviders_ExcludesProvidersNotReturnedBySignInManager()
    {
        _signInManager.GetExternalAuthenticationSchemesAsync()
            .Returns(new List<AuthenticationScheme>());

        IActionResult result = await _controller.GetExternalProviders();

        OkObjectResult okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        List<string> providers = okResult.Value.Should().BeOfType<List<string>>().Subject;
        providers.Should().BeEmpty();
    }

    [Fact]
    public async Task GetExternalProviders_WhenDisplayNameDiffersFromName_ReturnsSchemeName()
    {
        List<AuthenticationScheme> schemes = new()
        {
            new AuthenticationScheme("google-oidc", "Sign in with Google", typeof(IAuthenticationHandler))
        };
        _signInManager.GetExternalAuthenticationSchemesAsync()
            .Returns(schemes);

        IActionResult result = await _controller.GetExternalProviders();

        OkObjectResult okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        List<string> providers = okResult.Value.Should().BeOfType<List<string>>().Subject;
        providers.Should().ContainSingle().Which.Should().Be("google-oidc");
    }

    [Fact]
    public async Task GetExternalProviders_WhenDisplayNameDiffersFromName_DoesNotReturnDisplayName()
    {
        List<AuthenticationScheme> schemes = new()
        {
            new AuthenticationScheme("google-oidc", "Sign in with Google", typeof(IAuthenticationHandler))
        };
        _signInManager.GetExternalAuthenticationSchemesAsync()
            .Returns(schemes);

        IActionResult result = await _controller.GetExternalProviders();

        OkObjectResult okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        List<string> providers = okResult.Value.Should().BeOfType<List<string>>().Subject;
        providers.Should().NotContain("Sign in with Google");
    }

    [Fact]
    public async Task GetExternalProviders_WhenDisplayNameIsNull_ReturnsSchemeName()
    {
        List<AuthenticationScheme> schemes = new()
        {
            new AuthenticationScheme("google-oidc", null, typeof(IAuthenticationHandler))
        };
        _signInManager.GetExternalAuthenticationSchemesAsync()
            .Returns(schemes);

        IActionResult result = await _controller.GetExternalProviders();

        OkObjectResult okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        List<string> providers = okResult.Value.Should().BeOfType<List<string>>().Subject;
        providers.Should().ContainSingle().Which.Should().Be("google-oidc");
    }

    [Fact]
    public async Task GetExternalProviders_ReturnsEverySchemeInOrder()
    {
        List<AuthenticationScheme> schemes = new()
        {
            new AuthenticationScheme("google-oidc", "Sign in with Google", typeof(IAuthenticationHandler)),
            new AuthenticationScheme("Microsoft", "Microsoft", typeof(IAuthenticationHandler)),
            new AuthenticationScheme("corp-saml", null, typeof(IAuthenticationHandler))
        };
        _signInManager.GetExternalAuthenticationSchemesAsync()
            .Returns(schemes);

        IActionResult result = await _controller.GetExternalProviders();

        OkObjectResult okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        List<string> providers = okResult.Value.Should().BeOfType<List<string>>().Subject;
        providers.Should().Equal("google-oidc", "Microsoft", "corp-saml");
    }

    [Fact]
    public async Task GetExternalProviders_ReturnedProvider_IsAcceptedByExternalLogin()
    {
        AuthenticationScheme scheme = new("google-oidc", "Sign in with Google", typeof(IAuthenticationHandler));
        _signInManager.GetExternalAuthenticationSchemesAsync()
            .Returns(new List<AuthenticationScheme> { scheme });

        // Register the scheme name while rejecting its display label.
        _authSchemeProvider.GetSchemeAsync("google-oidc").Returns(scheme);
        _authSchemeProvider.GetSchemeAsync("Sign in with Google").Returns((AuthenticationScheme?)null);
        _redirectUriValidator.IsAllowedAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);

        IActionResult listResult = await _controller.GetExternalProviders();
        List<string> providers = ((OkObjectResult)listResult).Value.Should().BeOfType<List<string>>().Subject;

        IActionResult loginResult = await _controller.ExternalLogin(providers[0], "http://localhost:5002");

        loginResult.Should().BeOfType<ChallengeResult>();
    }

    [Fact]
    public async Task GetExternalProviders_ReturnedProvider_IsNotRejectedAsUnsupportedProvider()
    {
        AuthenticationScheme scheme = new("google-oidc", "Sign in with Google", typeof(IAuthenticationHandler));
        _signInManager.GetExternalAuthenticationSchemesAsync()
            .Returns(new List<AuthenticationScheme> { scheme });

        _authSchemeProvider.GetSchemeAsync("google-oidc").Returns(scheme);
        _authSchemeProvider.GetSchemeAsync("Sign in with Google").Returns((AuthenticationScheme?)null);
        _redirectUriValidator.IsAllowedAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);

        IActionResult listResult = await _controller.GetExternalProviders();
        List<string> providers = ((OkObjectResult)listResult).Value.Should().BeOfType<List<string>>().Subject;

        IActionResult loginResult = await _controller.ExternalLogin(providers[0], "http://localhost:5002");

        loginResult.Should().NotBeOfType<ProblemResult>();
    }
}
