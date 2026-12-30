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
    [Fact]
    public async Task AdminClearLockout_WhenUserFound_ReturnsOk()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        string targetUserId = user.Id.ToString();
        _userManager.FindByIdAsync(targetUserId).Returns(user);
        _userManager.SetLockoutEndDateAsync(user, null).Returns(IdentityResult.Success);
        _userManager.ResetAccessFailedCountAsync(user).Returns(IdentityResult.Success);

        IActionResult result = await _controller.AdminClearLockout(targetUserId, CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("succeeded");
    }

    [Fact]
    public async Task AdminClearLockout_WhenUserFound_CallsMfaLockoutResetAsync()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        string targetUserId = user.Id.ToString();
        _userManager.FindByIdAsync(targetUserId).Returns(user);
        _userManager.SetLockoutEndDateAsync(user, null).Returns(IdentityResult.Success);
        _userManager.ResetAccessFailedCountAsync(user).Returns(IdentityResult.Success);

        await _controller.AdminClearLockout(targetUserId, CancellationToken.None);

        await _mfaLockoutService.Received(1).ResetAsync(user.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AdminClearLockout_WhenUserHasNoActiveLockout_StillCallsMfaLockoutResetAsync()
    {
        // Reset is requested even without an active lockout.
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        string targetUserId = user.Id.ToString();
        _userManager.FindByIdAsync(targetUserId).Returns(user);
        _userManager.SetLockoutEndDateAsync(user, null).Returns(IdentityResult.Success);
        _userManager.ResetAccessFailedCountAsync(user).Returns(IdentityResult.Success);

        IActionResult result = await _controller.AdminClearLockout(targetUserId, CancellationToken.None);

        result.Should().BeOfType<OkObjectResult>();
        await _mfaLockoutService.Received(1).ResetAsync(user.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AdminClearLockout_WhenUserNotFound_AnswersUserNotFoundWithoutCallingResetAsync()
    {
        string targetUserId = Guid.NewGuid().ToString();
        _userManager.FindByIdAsync(targetUserId).Returns((WallowUser?)null);

        IActionResult result = await _controller.AdminClearLockout(targetUserId, CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        problem.Code.Should().Be(IdentityErrors.UserNotFound.Code);
        await _mfaLockoutService.DidNotReceive().ResetAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AdminClearLockout_OnSuccess_PublishesUserMfaLockoutClearedEvent()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        string targetUserId = user.Id.ToString();
        _userManager.FindByIdAsync(targetUserId).Returns(user);
        _userManager.SetLockoutEndDateAsync(user, null).Returns(IdentityResult.Success);
        _userManager.ResetAccessFailedCountAsync(user).Returns(IdentityResult.Success);

        await _controller.AdminClearLockout(targetUserId, CancellationToken.None);

        await _messageBus.Received(1).PublishAsync(
            Arg.Is<UserMfaLockoutClearedEvent>(e =>
                e.UserId == user.Id &&
                e.TenantId == null &&
                e.ClearedByUserId == Guid.Parse(TestUserId)));
    }
}
