using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Contracts.Identity.Events;
using Wolverine;
using AccountLoginRequest = Wallow.Identity.Api.Contracts.Requests.AccountLoginRequest;
using MfaVerifyRequest = Wallow.Identity.Api.Contracts.Requests.MfaVerifyRequest;

namespace Wallow.Identity.Tests.Api.Controllers;

/// <summary>
/// Checks authentication audit event fields, including null TenantId before organization selection.
/// </summary>
public partial class AccountControllerAuditTests
{
    private readonly SignInManager<WallowUser> _signInManager;
    private readonly UserManager<WallowUser> _userManager;
    private readonly IMessageBus _messageBus;
    private readonly IMfaExemptionChecker _mfaExemptionChecker;
    private readonly IMfaPartialAuthService _mfaPartialAuthService;
    private readonly IMfaService _mfaService;
    private readonly IOrganizationMfaPolicyService _orgMfaPolicyService;
    private readonly IMfaLockoutService _mfaLockoutService;
    private readonly AccountController _controller;

    private const string TestEmail = "test@example.com";
    private const string TestPassword = "Password123!";
    private const string TestIpAddress = "192.168.1.100";

    public AccountControllerAuditTests()
    {
        _userManager = Substitute.For<UserManager<WallowUser>>(
            Substitute.For<IUserStore<WallowUser>>(), null, null, null, null, null, null, null, null);

        _signInManager = Substitute.For<SignInManager<WallowUser>>(
            _userManager,
            Substitute.For<IHttpContextAccessor>(),
            Substitute.For<IUserClaimsPrincipalFactory<WallowUser>>(),
            null, null, null, null);

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AuthUrl"] = "https://auth.example.com"
            })
            .Build();

        _messageBus = Substitute.For<IMessageBus>();
        _mfaExemptionChecker = Substitute.For<IMfaExemptionChecker>();
        _mfaService = Substitute.For<IMfaService>();
        _mfaPartialAuthService = Substitute.For<IMfaPartialAuthService>();
        _orgMfaPolicyService = Substitute.For<IOrganizationMfaPolicyService>();
        _mfaLockoutService = Substitute.For<IMfaLockoutService>();

        _controller = new AccountController(
            _signInManager,
            configuration,
            Substitute.For<IRedirectUriValidator>(),
            new EphemeralDataProtectionProvider(),
            Substitute.For<IAuthenticationSchemeProvider>(),
            _messageBus,
            Substitute.For<IClientTenantResolver>(),
            Substitute.For<IPasswordlessService>(),
            _mfaExemptionChecker,
            _mfaService,
            _mfaPartialAuthService,
            _orgMfaPolicyService,
            _mfaLockoutService,
            Substitute.For<IConnectionMultiplexer>(),
            Substitute.For<ILogger<AccountController>>(),
            TimeProvider.System,
            Substitute.For<IEmailChangeRateLimiter>());

        DefaultHttpContext httpContext = new();
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse(TestIpAddress);
        _controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
    }

    private WallowUser CreateTestUser()
    {
        return WallowUser.Create("Test", "User", TestEmail, TimeProvider.System);
    }
}
