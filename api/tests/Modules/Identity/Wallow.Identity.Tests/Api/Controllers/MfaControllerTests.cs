using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class MfaControllerTests
{
    private readonly IMfaService _mfaService;
    private readonly IMfaPartialAuthService _mfaPartialAuthService = Substitute.For<IMfaPartialAuthService>();
    private readonly IMfaLockoutService _mfaLockoutService;
    private readonly UserManager<WallowUser> _userManager;
    private readonly IMessageBus _messageBus;
    private readonly MfaController _controller;
    private const string TestUserId = "550e8400-e29b-41d4-a716-446655440000";

    public MfaControllerTests()
    {
        _mfaService = Substitute.For<IMfaService>();
        _mfaLockoutService = Substitute.For<IMfaLockoutService>();
        _userManager = Substitute.For<UserManager<WallowUser>>(
            Substitute.For<IUserStore<WallowUser>>(), null, null, null, null, null, null, null, null);
        _messageBus = Substitute.For<IMessageBus>();

        _mfaService.SerializeBackupCodesForStorage(Arg.Any<IReadOnlyList<string>>())
            .Returns("[]");

        IDataProtectionProvider dataProtectionProvider = Substitute.For<IDataProtectionProvider>();
        ILogger<MfaController> logger = Substitute.For<ILogger<MfaController>>();
        _controller = new MfaController(_mfaService, _mfaPartialAuthService, _mfaLockoutService, _userManager, _messageBus, dataProtectionProvider, logger);

        ClaimsIdentity identity = new(
            [new Claim(ClaimTypes.NameIdentifier, TestUserId)],
            "TestAuth");
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(identity)
            }
        };
    }
}
