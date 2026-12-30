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
    private readonly SignInManager<WallowUser> _signInManager;
    private readonly UserManager<WallowUser> _userManager;
    private readonly IMfaPartialAuthService _mfaPartialAuthService;
    private readonly IMfaService _mfaService;
    private readonly IMfaExemptionChecker _mfaExemptionChecker;
    private readonly IOrganizationMfaPolicyService _orgMfaPolicyService;
    private readonly AccountController _controller;

    private const string TestEmail = "test@example.com";
    private const string TestPassword = "Password123!";

    public AccountControllerLoginTests()
    {
        IUserStore<WallowUser> userStore = Substitute.For<IUserStore<WallowUser>>();
        _userManager = Substitute.For<UserManager<WallowUser>>(
            userStore, null, null, null, null, null, null, null, null);

        _signInManager = Substitute.For<SignInManager<WallowUser>>(
            _userManager,
            Substitute.For<IHttpContextAccessor>(),
            Substitute.For<IUserClaimsPrincipalFactory<WallowUser>>(),
            null, null, null, null);

        IConfiguration configuration = Substitute.For<IConfiguration>();
        configuration["AuthUrl"].Returns("https://auth.example.com");

        IRedirectUriValidator redirectUriValidator = Substitute.For<IRedirectUriValidator>();
        IDataProtectionProvider dataProtectionProvider = Substitute.For<IDataProtectionProvider>();
        IAuthenticationSchemeProvider authSchemeProvider = Substitute.For<IAuthenticationSchemeProvider>();
        IMessageBus messageBus = Substitute.For<IMessageBus>();
        IClientTenantResolver clientTenantResolver = Substitute.For<IClientTenantResolver>();
        IPasswordlessService passwordlessService = Substitute.For<IPasswordlessService>();
        _mfaExemptionChecker = Substitute.For<IMfaExemptionChecker>();
        _mfaService = Substitute.For<IMfaService>();
        _mfaPartialAuthService = Substitute.For<IMfaPartialAuthService>();
        _orgMfaPolicyService = Substitute.For<IOrganizationMfaPolicyService>();
        ILogger<AccountController> logger = Substitute.For<ILogger<AccountController>>();
        TimeProvider timeProvider = TimeProvider.System;

        _controller = new AccountController(
            _signInManager,
            configuration,
            redirectUriValidator,
            dataProtectionProvider,
            authSchemeProvider,
            messageBus,
            clientTenantResolver,
            passwordlessService,
            _mfaExemptionChecker,
            _mfaService,
            _mfaPartialAuthService,
            _orgMfaPolicyService,
            Substitute.For<IMfaLockoutService>(),
            Substitute.For<IConnectionMultiplexer>(),
            logger,
            timeProvider,
            Substitute.For<IEmailChangeRateLimiter>());

        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };
    }

    private WallowUser CreateTestUser(bool mfaEnabled = false, DateTimeOffset? mfaGraceDeadline = null)
    {
        WallowUser user = WallowUser.Create("Test", "User", TestEmail, TimeProvider.System);
        if (mfaEnabled)
        {
            // Set fixture state without running MFA enrollment.
            typeof(WallowUser).GetProperty(nameof(WallowUser.MfaEnabled))!
                .SetValue(user, true);
        }
        if (mfaGraceDeadline.HasValue)
        {
            typeof(WallowUser).GetProperty(nameof(WallowUser.MfaGraceDeadline))!
                .SetValue(user, mfaGraceDeadline.Value);
        }
        return user;
    }
}
