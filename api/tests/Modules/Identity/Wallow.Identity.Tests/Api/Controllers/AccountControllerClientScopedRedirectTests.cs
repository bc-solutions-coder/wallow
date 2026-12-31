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
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

/// <summary>
/// Checks that redirect validation receives the requesting client ID.
/// </summary>
public partial class AccountControllerClientScopedRedirectTests
{
    private const string AuthUrl = "http://localhost:5002";
    private const string ClientId = "client-a";

    /// <summary>
    /// URL allowed only for client-a by the validator stub.
    /// </summary>
    private const string ClientAUrl = "https://a.example.com/callback";

    private const string TestEmail = "client-scoped@test.com";
    private const string TestPassword = "Password123!";

    private readonly IIdentityMailIssuer _mail = Substitute.For<IIdentityMailIssuer>();
    private readonly AccountController _controller;
    private readonly SignInManager<WallowUser> _signInManager;
    private readonly UserManager<WallowUser> _userManager;
    private readonly IRedirectUriValidator _redirectUriValidator;
    private readonly IAuthenticationSchemeProvider _authSchemeProvider;
    private readonly IClientTenantResolver _clientTenantResolver;
    private readonly IMessageBus _messageBus;
    private readonly IDatabase _redisDb;

    public AccountControllerClientScopedRedirectTests()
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
                ["AuthUrl"] = AuthUrl
            })
            .Build();

        _redirectUriValidator = Substitute.For<IRedirectUriValidator>();
        _authSchemeProvider = Substitute.For<IAuthenticationSchemeProvider>();
        _clientTenantResolver = Substitute.For<IClientTenantResolver>();
        _messageBus = Substitute.For<IMessageBus>();

        IConnectionMultiplexer redis = Substitute.For<IConnectionMultiplexer>();
        _redisDb = Substitute.For<IDatabase>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object>()).Returns(_redisDb);

        _controller = new AccountController(
            _mail,
            _signInManager,
            configuration,
            _redirectUriValidator,
            new EphemeralDataProtectionProvider(),
            _authSchemeProvider,
            _messageBus,
            _clientTenantResolver,
            Substitute.For<IPasswordlessService>(),
            Substitute.For<IMfaExemptionChecker>(),
            Substitute.For<IMfaService>(),
            Substitute.For<IMfaPartialAuthService>(),
            Substitute.For<IOrganizationMfaPolicyService>(),
            Substitute.For<IMfaLockoutService>(),
            redis,
            Substitute.For<ILogger<AccountController>>(),
            TimeProvider.System,
            Substitute.For<IEmailChangeRateLimiter>());

        DefaultHttpContext httpContext = new();
        IAuthenticationService authService = Substitute.For<IAuthenticationService>();
        authService.SignOutAsync(Arg.Any<HttpContext>(), Arg.Any<string>(), Arg.Any<AuthenticationProperties>())
            .Returns(Task.CompletedTask);
        httpContext.RequestServices = new TestServiceProvider(authService);

        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = httpContext
        };

        IUrlHelper urlHelper = Substitute.For<IUrlHelper>();
        urlHelper.Action(Arg.Any<UrlActionContext>())
            .Returns("http://localhost:5001/v1/identity/auth/external-login-callback");
        _controller.Url = urlHelper;

        // Simulate the replay guard accepting a first exchange.
        _redisDb.StringSetAsync(
                Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(),
                Arg.Any<bool>(), Arg.Any<When>(), Arg.Any<CommandFlags>())
            .Returns(true);
    }

    /// <summary>
    /// Allows only the specified URI and client ID pair; all other calls return false.
    /// </summary>
    private void AllowOnlyForClient(string uri, string clientId)
    {
        _redirectUriValidator
            .IsAllowedAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        _redirectUriValidator
            .IsAllowedAsync(uri, clientId, Arg.Any<CancellationToken>())
            .Returns(true);
    }

    private void SetupRegisteredProvider(string provider = "Google")
    {
        _authSchemeProvider.GetSchemeAsync(provider)
            .Returns(new AuthenticationScheme(provider, provider, typeof(IAuthenticationHandler)));
    }

    private void SetupExternalLoginInfo(string provider = "Google")
    {
        ClaimsIdentity identity = new(new[]
        {
            new Claim(ClaimTypes.Email, TestEmail),
            new Claim("email_verified", "true")
        });
        ExternalLoginInfo info = new(new ClaimsPrincipal(identity), provider, "provider-key-123", provider);

        _signInManager.GetExternalLoginInfoAsync(Arg.Any<string>()).Returns(info);
        _signInManager.ExternalLoginSignInAsync(provider, "provider-key-123", false, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _userManager.GetUserAsync(_controller.User)
            .Returns(WallowUser.Create("Test", "User", TestEmail, TimeProvider.System));
    }

    /// <summary>
    /// Obtains a protected sign-in ticket through the login action.
    /// </summary>
    private async Task<string> CreateTicketViaLogin()
    {
        WallowUser user = WallowUser.Create("Test", "User", TestEmail, TimeProvider.System);
        _userManager.FindByEmailAsync(TestEmail).Returns(user);
        _signInManager.CheckPasswordSignInAsync(user, TestPassword, true)
            .Returns(Microsoft.AspNetCore.Identity.SignInResult.Success);

        IActionResult loginResult = await _controller.Login(
            new AccountLoginRequest(TestEmail, TestPassword, false), CancellationToken.None);

        OkObjectResult ok = loginResult.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("signInTicket").GetString()!;
    }

    #region Register

    private void SetupSuccessfulRegistration()
    {
        _clientTenantResolver.ResolveAsync(ClientId, Arg.Any<CancellationToken>())
            .Returns(new ClientTenantInfo(Guid.Empty, "Client A Org"));
        _userManager.CreateAsync(Arg.Any<WallowUser>(), TestPassword).Returns(IdentityResult.Success);
        _userManager.GenerateEmailConfirmationTokenAsync(Arg.Any<WallowUser>()).Returns("token123");
    }

    #endregion

    private sealed class TestServiceProvider(IAuthenticationService authenticationService) : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(IAuthenticationService))
            {
                return authenticationService;
            }
            return null;
        }
    }
}
