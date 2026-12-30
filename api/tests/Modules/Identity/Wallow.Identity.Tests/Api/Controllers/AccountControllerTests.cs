using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerTests
{
    private readonly AccountController _controller;
    private readonly SignInManager<WallowUser> _signInManager;
    private readonly UserManager<WallowUser> _userManager;
    private readonly IRedirectUriValidator _redirectUriValidator;
    private readonly IDataProtectionProvider _dataProtectionProvider;

    public AccountControllerTests()
    {
        _userManager = Substitute.For<UserManager<WallowUser>>(
            Substitute.For<IUserStore<WallowUser>>(), null, null, null, null, null, null, null, null);

        _signInManager = Substitute.For<SignInManager<WallowUser>>(
            _userManager,
            Substitute.For<IHttpContextAccessor>(),
            Substitute.For<IUserClaimsPrincipalFactory<WallowUser>>(),
            Substitute.For<IOptions<IdentityOptions>>(),
            Substitute.For<ILogger<SignInManager<WallowUser>>>(),
            Substitute.For<IAuthenticationSchemeProvider>(),
            Substitute.For<IUserConfirmation<WallowUser>>());

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AuthUrl"] = "http://localhost:5002"
            })
            .Build();

        _redirectUriValidator = Substitute.For<IRedirectUriValidator>();
        _dataProtectionProvider = Substitute.For<IDataProtectionProvider>();

        _controller = new AccountController(
            _signInManager,
            configuration,
            _redirectUriValidator,
            _dataProtectionProvider,
            Substitute.For<IAuthenticationSchemeProvider>(),
            Substitute.For<IMessageBus>(),
            Substitute.For<IClientTenantResolver>(),
            Substitute.For<IPasswordlessService>(),
            Substitute.For<IMfaExemptionChecker>(),
            Substitute.For<IMfaService>(),
            Substitute.For<IMfaPartialAuthService>(),
            Substitute.For<IOrganizationMfaPolicyService>(),
            Substitute.For<IMfaLockoutService>(),
            Substitute.For<IConnectionMultiplexer>(),
            Substitute.For<ILogger<AccountController>>(),
            TimeProvider.System,
            Substitute.For<IEmailChangeRateLimiter>());

        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };
    }

    #region Login

    [Fact]
    public async Task Login_WithNullUser_ReturnsUnauthorized()
    {
        _userManager.FindByEmailAsync("unknown@test.com").Returns((WallowUser?)null);

        IActionResult result = await _controller.Login(new AccountLoginRequest("unknown@test.com", "password", false), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthInvalidCredentials.Code);
    }

    [Fact]
    public async Task Login_WithValidCredentials_ReturnsOkWithTicket()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);

        IDataProtector innerProtector = Substitute.For<IDataProtector>();
        _dataProtectionProvider.CreateProtector("SignInTicket").Returns(innerProtector);
        innerProtector.CreateProtector("").Returns(innerProtector);

        // The time-limited wrapper delegates protection to this base protector.
        innerProtector.Protect(Arg.Any<byte[]>()).Returns(new byte[] { 1, 2, 3 });

        IActionResult result = await _controller.Login(new AccountLoginRequest("test@test.com", "password", false), CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("succeeded");
    }

    [Fact]
    public async Task Login_WithLockedOutUser_Returns423()
    {
        WallowUser user = WallowUser.Create("Test", "User", "locked@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("locked@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.LockedOut);

        IActionResult result = await _controller.Login(new AccountLoginRequest("locked@test.com", "password", false), CancellationToken.None);

        ObjectResult statusResult = result.Should().BeAssignableTo<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(423);
    }

    [Fact]
    public async Task Login_WithNotAllowedUser_Returns403()
    {
        WallowUser user = WallowUser.Create("Test", "User", "unconfirmed@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("unconfirmed@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.NotAllowed);

        IActionResult result = await _controller.Login(new AccountLoginRequest("unconfirmed@test.com", "password", false), CancellationToken.None);

        ObjectResult statusResult = result.Should().BeAssignableTo<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Login_WithWrongPassword_ReturnsUnauthorized()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "wrong", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Failed);

        IActionResult result = await _controller.Login(new AccountLoginRequest("test@test.com", "wrong", false), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthInvalidCredentials.Code);
    }

    #endregion

    #region ValidateRedirectUri

    [Fact]
    public async Task ValidateRedirectUri_WithNullUri_ReturnsFalse()
    {
        IActionResult result = await _controller.ValidateRedirectUri(null, null, CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("false");
    }

    [Fact]
    public async Task ValidateRedirectUri_WithAllowedUri_ReturnsTrue()
    {
        _redirectUriValidator.IsAllowedAsync("http://localhost:5002", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);

        IActionResult result = await _controller.ValidateRedirectUri("http://localhost:5002", null, CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("true");
    }

    [Fact]
    public async Task ValidateRedirectUri_WithDisallowedUri_ReturnsFalse()
    {
        _redirectUriValidator.IsAllowedAsync("http://evil.com", Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(false);

        IActionResult result = await _controller.ValidateRedirectUri("http://evil.com", null, CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("false");
    }

    #endregion

    #region SignOut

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

    #endregion

    #region ExchangeTicket

    [Fact]
    public async Task ExchangeTicket_WithInvalidTicket_ReturnsBadRequest()
    {
        // Simulate failure while unprotecting the ticket.
        IDataProtector innerProtector = Substitute.For<IDataProtector>();
        _dataProtectionProvider.CreateProtector("SignInTicket").Returns(innerProtector);
        innerProtector.CreateProtector("").Returns(innerProtector);
        innerProtector.When(p => p.Unprotect(Arg.Any<byte[]>()))
            .Do(_ => throw new System.Security.Cryptography.CryptographicException());

        IActionResult result = await _controller.ExchangeTicket("invalid-ticket", null);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthTicketInvalid.Code);
    }

    #endregion
}
