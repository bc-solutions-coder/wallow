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
    private readonly AccountController _controller;
    private readonly SignInManager<WallowUser> _signInManager;
    private readonly UserManager<WallowUser> _userManager;
    private readonly IRedirectUriValidator _redirectUriValidator;
    private readonly EphemeralDataProtectionProvider _dataProtectionProvider;
    private readonly IAuthenticationSchemeProvider _authSchemeProvider;
    private readonly IMessageBus _messageBus;
    private readonly IClientTenantResolver _clientTenantResolver;
    private readonly IPasswordlessService _passwordlessService;

    public AccountControllerAdditionalTests()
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
        _dataProtectionProvider = new EphemeralDataProtectionProvider();
        _authSchemeProvider = Substitute.For<IAuthenticationSchemeProvider>();
        _messageBus = Substitute.For<IMessageBus>();
        _clientTenantResolver = Substitute.For<IClientTenantResolver>();
        _passwordlessService = Substitute.For<IPasswordlessService>();

        IConnectionMultiplexer redisMultiplexer = Substitute.For<IConnectionMultiplexer>();
        IDatabase redisDb = Substitute.For<IDatabase>();
        redisMultiplexer.GetDatabase(Arg.Any<int>(), Arg.Any<object>()).Returns(redisDb);
        redisDb.StringSetAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<bool>(), Arg.Any<When>(), Arg.Any<CommandFlags>()).Returns(true);

        _controller = new AccountController(
            _signInManager,
            configuration,
            _redirectUriValidator,
            _dataProtectionProvider,
            _authSchemeProvider,
            _messageBus,
            _clientTenantResolver,
            _passwordlessService,
            Substitute.For<IMfaExemptionChecker>(),
            Substitute.For<IMfaService>(),
            Substitute.For<IMfaPartialAuthService>(),
            Substitute.For<IOrganizationMfaPolicyService>(),
            Substitute.For<IMfaLockoutService>(),
            redisMultiplexer,
            Substitute.For<ILogger<AccountController>>(),
            TimeProvider.System,
            Substitute.For<IEmailChangeRateLimiter>());

        DefaultHttpContext httpContext = CreateHttpContextWithAuth();
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };

        IUrlHelper urlHelper = Substitute.For<IUrlHelper>();
        urlHelper.Action(Arg.Any<UrlActionContext>())
            .Returns("http://localhost:5001/callback?returnUrl=test");
        urlHelper.IsLocalUrl(Arg.Any<string>()).Returns(callInfo =>
        {
            string? url = callInfo.Arg<string>();
            return url != null && url.StartsWith('/');
        });
        _controller.Url = urlHelper;
    }

    private static DefaultHttpContext CreateHttpContextWithAuth()
    {
        IAuthenticationService authService = Substitute.For<IAuthenticationService>();
        authService.SignOutAsync(Arg.Any<HttpContext>(), Arg.Any<string>(), Arg.Any<AuthenticationProperties>())
            .Returns(Task.CompletedTask);
        authService.SignInAsync(Arg.Any<HttpContext>(), Arg.Any<string>(), Arg.Any<ClaimsPrincipal>(), Arg.Any<AuthenticationProperties>())
            .Returns(Task.CompletedTask);

        ServiceCollection services = new();
        services.AddSingleton(authService);
        DefaultHttpContext httpContext = new()
        {
            RequestServices = services.BuildServiceProvider()
        };
        return httpContext;
    }

    #region ExchangeTicket - Valid ticket

    [Fact]
    public async Task ExchangeTicket_WithValidTicketAndLocalReturnUrl_RedirectsToReturnUrl()
    {
        // Obtain a protected ticket through the login action.
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);

        IActionResult loginResult = await _controller.Login(new AccountLoginRequest("test@test.com", "password", false), CancellationToken.None);

        OkObjectResult ok = loginResult.Should().BeOfType<OkObjectResult>().Subject;
        string loginJson = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(loginJson);
        string ticket = doc.RootElement.GetProperty("signInTicket").GetString()!;

        IActionResult result = await _controller.ExchangeTicket(ticket, "/dashboard");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("/dashboard");
    }

    [Fact]
    public async Task ExchangeTicket_WithValidTicketAndNoReturnUrl_RedirectsToAuthUrl()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);

        IActionResult loginResult = await _controller.Login(new AccountLoginRequest("test@test.com", "password", true), CancellationToken.None);

        OkObjectResult ok = loginResult.Should().BeOfType<OkObjectResult>().Subject;
        string loginJson = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(loginJson);
        string ticket = doc.RootElement.GetProperty("signInTicket").GetString()!;

        IActionResult result = await _controller.ExchangeTicket(ticket, null);

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("http://localhost:5002");
    }

    [Fact]
    public async Task ExchangeTicket_WithValidTicketButUserNotFound_AnswersTicketInvalid()
    {
        WallowUser loginUser = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(loginUser);
        _signInManager.CheckPasswordSignInAsync(loginUser, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);

        IActionResult loginResult = await _controller.Login(new AccountLoginRequest("test@test.com", "password", false), CancellationToken.None);

        OkObjectResult ok = loginResult.Should().BeOfType<OkObjectResult>().Subject;
        string loginJson = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(loginJson);
        string ticket = doc.RootElement.GetProperty("signInTicket").GetString()!;

        // Simulate deletion between ticket issuance and exchange.
        _userManager.FindByEmailAsync("test@test.com").Returns((WallowUser?)null);

        IActionResult result = await _controller.ExchangeTicket(ticket, null);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthTicketInvalid.Code);
    }

    [Fact]
    public async Task ExchangeTicket_WithNonLocalReturnUrl_RedirectsToAuthUrl()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, "password", true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);

        IActionResult loginResult = await _controller.Login(new AccountLoginRequest("test@test.com", "password", false), CancellationToken.None);

        OkObjectResult ok = loginResult.Should().BeOfType<OkObjectResult>().Subject;
        string loginJson = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(loginJson);
        string ticket = doc.RootElement.GetProperty("signInTicket").GetString()!;

        IActionResult result = await _controller.ExchangeTicket(ticket, "http://evil.com");

        RedirectResult redirect = result.Should().BeOfType<RedirectResult>().Subject;
        redirect.Url.Should().Be("http://localhost:5002");
    }

    [Fact]
    public async Task ExchangeTicket_WithFormatException_AnswersTicketInvalid()
    {
        IActionResult result = await _controller.ExchangeTicket("not-base64-!@#$", null);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthTicketInvalid.Code);
    }

    #endregion

    #region ExternalLogin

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

    #endregion

    #region ExternalLoginCallback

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

    #endregion

    private static string ProtectExternalLoginState(IDataProtector protector, string email, bool emailVerified)
    {
        return protector.Protect(JsonSerializer.Serialize(new
        {
            LoginProvider = "Google",
            ProviderKey = "key-123",
            Email = email,
            FirstName = "Jane",
            LastName = "Doe",
            EmailVerified = emailVerified
        }));
    }

    #region CompleteExternalRegistration

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExternalRegistration_WithPipesInNames_PreservesUnverifiedIdentity(bool existingAccount)
    {
        ClaimsPrincipal principal = new(new ClaimsIdentity([
            new Claim(ClaimTypes.Email, "new@test.com"),
            new Claim(ClaimTypes.GivenName, "Jane|Doe|True"),
            new Claim(ClaimTypes.Surname, "Smith|Jones"),
            new Claim("email_verified", "false")
        ]));
        ExternalLoginInfo loginInfo = new(principal, "Google", "key-123", "Google");
        _signInManager.GetExternalLoginInfoAsync(Arg.Any<string>()).Returns(loginInfo);
        _signInManager.ExternalLoginSignInAsync("Google", "key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        WallowUser? existingUser = existingAccount
            ? WallowUser.Create("Victim", "User", "new@test.com", TimeProvider.System)
            : null;
        _userManager.FindByEmailAsync("new@test.com").Returns(existingUser);
        _userManager.CreateAsync(Arg.Any<WallowUser>()).Returns(IdentityResult.Success);
        _userManager.AddLoginAsync(Arg.Any<WallowUser>(), Arg.Any<UserLoginInfo>()).Returns(IdentityResult.Success);
        _userManager.GenerateEmailConfirmationTokenAsync(Arg.Any<WallowUser>()).Returns("verify-token");

        IActionResult callback = await _controller.ExternalLoginCallback("http://localhost:5002");
        callback.Should().BeOfType<RedirectResult>().Which.Url.Should().Contain("accept-terms");
        string cookie = _controller.Response.Headers.SetCookie.ToString().Split(';')[0];
        DefaultHttpContext completionContext = CreateHttpContextWithAuth();
        completionContext.Request.Headers.Cookie = cookie;
        _controller.ControllerContext = new ControllerContext { HttpContext = completionContext };

        IActionResult completion = await _controller.CompleteExternalRegistration(true, "http://localhost:5002");

        if (existingAccount)
        {
            completion.Should().BeOfType<RedirectResult>().Which.Url.Should().Contain("error=external_login_failed");
            await _userManager.DidNotReceive().AddLoginAsync(Arg.Any<WallowUser>(), Arg.Any<UserLoginInfo>());
            await _signInManager.DidNotReceive().SignInAsync(Arg.Any<WallowUser>(), Arg.Any<bool>(), Arg.Any<string?>());
        }
        else
        {
            completion.Should().BeOfType<RedirectResult>().Which.Url.Should().Be("http://localhost:5002");
            await _userManager.Received(1).CreateAsync(Arg.Is<WallowUser>(user =>
                user.FirstName == "Jane|Doe|True" && user.LastName == "Smith|Jones" && !user.EmailConfirmed));
            await _userManager.Received(1).GenerateEmailConfirmationTokenAsync(Arg.Any<WallowUser>());
            await _userManager.DidNotReceive().ConfirmEmailAsync(Arg.Any<WallowUser>(), Arg.Any<string>());
        }
    }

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

    #endregion

    #region GetExternalProviders - DisplayName fallback

    [Fact]
    public async Task GetExternalProviders_WithNoDisplayName_UsesSchemeNameAsFallback()
    {
        List<AuthenticationScheme> schemes =
        [
            new AuthenticationScheme("google-oidc", null, typeof(IAuthenticationHandler))
        ];
        _signInManager.GetExternalAuthenticationSchemesAsync().Returns(schemes);

        IActionResult result = await _controller.GetExternalProviders();

        OkObjectResult okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        List<string> providers = okResult.Value.Should().BeOfType<List<string>>().Subject;
        providers.Should().ContainSingle().Which.Should().Be("google-oidc");
    }

    #endregion

    #region GetClientTenant

    [Fact]
    public async Task GetClientTenant_NotFound_AnswersNotFoundProblem()
    {
        _clientTenantResolver.ResolveAsync("unknown-client", Arg.Any<CancellationToken>())
            .Returns((ClientTenantInfo?)null);

        IActionResult result = await _controller.GetClientTenant("unknown-client");

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        problem.Code.Should().Be(SharedErrors.NotFound.Code);
    }

    [Fact]
    public async Task GetClientTenant_Found_ReturnsOkWithTenantInfo()
    {
        Guid tenantId = Guid.NewGuid();
        _clientTenantResolver.ResolveAsync("my-client", Arg.Any<CancellationToken>())
            .Returns(new ClientTenantInfo(tenantId, "My Org"));

        IActionResult result = await _controller.GetClientTenant("my-client");

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain(tenantId.ToString());
        json.Should().Contain("My Org");
    }

    #endregion

    #region ExchangeTicket - Invalid ticket additional

    [Fact]
    public async Task ExchangeTicket_WithEmptyTicket_AnswersTicketInvalid()
    {
        IActionResult result = await _controller.ExchangeTicket("", null);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthTicketInvalid.Code);
    }

    #endregion
}
