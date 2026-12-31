using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Contracts.Identity.Events;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

/// <summary>
/// Checks that registration preserves safe return URLs on email-verification links,
/// including local invitation paths that the absolute-URI validator does not admit.
/// </summary>
public class AccountControllerRegisterReturnUrlTests
{
    private const string AuthUrl = "http://localhost:5002";
    private const string TestEmail = "register-returnurl@test.com";
    private const string TestPassword = "Password123!";
    private const string InvitationReturnUrl = "/invitation?token=invite-token-123";

    private readonly IIdentityMailIssuer _mail = Substitute.For<IIdentityMailIssuer>();
    private readonly AccountController _controller;
    private readonly UserManager<WallowUser> _userManager;
    private readonly IRedirectUriValidator _redirectUriValidator;
    private readonly IMessageBus _messageBus;

    public AccountControllerRegisterReturnUrlTests()
    {
        _userManager = Substitute.For<UserManager<WallowUser>>(
            Substitute.For<IUserStore<WallowUser>>(), null, null, null, null, null, null, null, null);

        SignInManager<WallowUser> signInManager = Substitute.For<SignInManager<WallowUser>>(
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
        _messageBus = Substitute.For<IMessageBus>();

        IConnectionMultiplexer redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object>()).Returns(Substitute.For<IDatabase>());

        _controller = new AccountController(
            _mail,
            signInManager,
            configuration,
            _redirectUriValidator,
            new EphemeralDataProtectionProvider(),
            Substitute.For<IAuthenticationSchemeProvider>(),
            _messageBus,
            Substitute.For<IClientTenantResolver>(),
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
        _controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        // Exercise real local-URL validation.
        _controller.Url = new UrlHelper(
            new ActionContext(httpContext, new RouteData(), new ActionDescriptor()));

        _userManager.CreateAsync(Arg.Any<WallowUser>(), TestPassword).Returns(IdentityResult.Success);
        _userManager.GenerateEmailConfirmationTokenAsync(Arg.Any<WallowUser>()).Returns("token123");

        // Default to rejecting absolute URLs; individual tests may allow a specific one.
        _redirectUriValidator
            .IsAllowedAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(false);
    }

    [Fact]
    public async Task Register_WithAnInvitationReturnUrl_PutsItOnTheVerificationLink()
    {
        await RegisterWithReturnUrlAsync(InvitationReturnUrl);

        await _mail.Received(1).RecordAsync(Arg.Is<EmailVerificationRequestedEvent>(e =>
            e.VerifyUrl.Contains(
                $"returnUrl={Uri.EscapeDataString(InvitationReturnUrl)}", StringComparison.Ordinal)), Arg.Any<WallowUser>(), Arg.Any<string>());
    }

    [Fact]
    public async Task Register_WithAnInvitationReturnUrl_EncodesItAsOneParameter()
    {
        await RegisterWithReturnUrlAsync(InvitationReturnUrl);

        // Encode the nested URL as one query value so its delimiters survive verification.
        await _mail.Received(1).RecordAsync(Arg.Is<EmailVerificationRequestedEvent>(e =>
            !e.VerifyUrl.Contains("returnUrl=/invitation", StringComparison.Ordinal)), Arg.Any<WallowUser>(), Arg.Any<string>());
    }

    [Theory]
    [InlineData("//evil.example/invitation")]
    [InlineData("https://evil.example/invitation")]
    [InlineData("/\\evil.example/invitation")]
    public async Task Register_WithAReturnUrlThatLeavesThisSite_DropsIt(string returnUrl)
    {
        await RegisterWithReturnUrlAsync(returnUrl);

        await _mail.Received(1).RecordAsync(Arg.Is<EmailVerificationRequestedEvent>(e =>
            !e.VerifyUrl.Contains("returnUrl=", StringComparison.Ordinal)), Arg.Any<WallowUser>(), Arg.Any<string>());
    }

    [Fact]
    public async Task Register_WithAnAllowListedAbsoluteReturnUrl_StillPutsItOnTheLink()
    {
        const string absolute = "https://app.example.com/dashboard";
        _redirectUriValidator
            .IsAllowedAsync(absolute, Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);

        await RegisterWithReturnUrlAsync(absolute);

        await _mail.Received(1).RecordAsync(Arg.Is<EmailVerificationRequestedEvent>(e =>
            e.VerifyUrl.Contains(
                $"returnUrl={Uri.EscapeDataString(absolute)}", StringComparison.Ordinal)), Arg.Any<WallowUser>(), Arg.Any<string>());
    }

    [Fact]
    public async Task Register_WithAnInvitationReturnUrl_CreatesNoMembership()
    {
        await RegisterWithReturnUrlAsync(InvitationReturnUrl);

        // Registration must not publish an organization membership event.
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<OrganizationMemberAddedEvent>());
    }

    private async Task RegisterWithReturnUrlAsync(string returnUrl)
    {
        IActionResult result = await _controller.Register(new AccountRegisterRequest(
            TestEmail, TestPassword, TestPassword, null, null, returnUrl));

        result.Should().BeOfType<OkObjectResult>();
    }
}
