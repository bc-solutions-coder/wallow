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
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    private readonly IIdentityMailIssuer _mail = Substitute.For<IIdentityMailIssuer>();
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

        _mail.TryClaimAsync(Arg.Any<Guid>(), Arg.Any<string>(), "valid-token")
            .Returns(new IdentityMailClaim(Guid.NewGuid(), Guid.NewGuid(), "test@test.com", "stamp"));
        _controller = new AccountController(
            _mail,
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

    #endregion
}
