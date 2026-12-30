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
    private readonly AccountController _controller;
    private readonly SignInManager<WallowUser> _signInManager;
    private readonly UserManager<WallowUser> _userManager;
    private readonly IRedirectUriValidator _redirectUriValidator;
    private readonly IAuthenticationSchemeProvider _authSchemeProvider;
    private readonly IMfaExemptionChecker _mfaExemptionChecker;
    private readonly IMfaPartialAuthService _mfaPartialAuthService;
    private readonly IOrganizationMfaPolicyService _orgMfaPolicyService;
    private readonly IMessageBus _messageBus;
    private readonly IDataProtectionProvider _dataProtectionProvider;

    public AccountControllerExternalLoginTests()
    {
        IUserStore<WallowUser> userStore = Substitute.For<IUserStore<WallowUser>>();
        _userManager = Substitute.For<UserManager<WallowUser>>(
            userStore, null, null, null, null, null, null, null, null);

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
        _authSchemeProvider = Substitute.For<IAuthenticationSchemeProvider>();
        _dataProtectionProvider = Substitute.For<IDataProtectionProvider>();
        _messageBus = Substitute.For<IMessageBus>();
        _mfaExemptionChecker = Substitute.For<IMfaExemptionChecker>();
        _mfaPartialAuthService = Substitute.For<IMfaPartialAuthService>();
        _orgMfaPolicyService = Substitute.For<IOrganizationMfaPolicyService>();

        _controller = new AccountController(
            _signInManager,
            configuration,
            _redirectUriValidator,
            _dataProtectionProvider,
            _authSchemeProvider,
            _messageBus,
            Substitute.For<IClientTenantResolver>(),
            Substitute.For<IPasswordlessService>(),
            _mfaExemptionChecker,
            Substitute.For<IMfaService>(),
            _mfaPartialAuthService,
            _orgMfaPolicyService,
            Substitute.For<IMfaLockoutService>(),
            Substitute.For<IConnectionMultiplexer>(),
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
        urlHelper.Action(Arg.Any<UrlActionContext>()).Returns("http://localhost:5001/v1/identity/auth/external-login-callback?returnUrl=http://localhost:5002");
        _controller.Url = urlHelper;
    }

    private WallowUser CreateTestUser(bool mfaEnabled = false)
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@example.com", TimeProvider.System);
        if (mfaEnabled)
        {
            typeof(WallowUser).GetProperty(nameof(WallowUser.MfaEnabled))!
                .SetValue(user, true);
        }
        return user;
    }

    private void SetupExternalLoginInfo(string provider = "Google", string email = "test@example.com")
    {
        ClaimsIdentity identity = new(new[]
        {
            new Claim(ClaimTypes.Email, email),
            new Claim("email_verified", "true")
        });
        ClaimsPrincipal principal = new(identity);
        ExternalLoginInfo info = new(principal, provider, "provider-key-123", provider);

        _signInManager.GetExternalLoginInfoAsync(Arg.Any<string>())
            .Returns(info);
    }

    /// <summary>
    /// Minimal service provider so HttpContext.SignOutAsync resolves IAuthenticationService.
    /// </summary>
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
