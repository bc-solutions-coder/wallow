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
    public async Task Disable_WithWrongPassword_ReturnsBadRequest()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        user.EnableMfa("totp", "encrypted-secret");
        _userManager.FindByIdAsync(TestUserId).Returns(user);
        _userManager.CheckPasswordAsync(user, "wrong-password").Returns(false);

        IActionResult result = await _controller.Disable(
            new MfaDisableRequest("wrong-password"), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.MfaPasswordInvalid.Code);
    }

    [Fact]
    public async Task Disable_WhenMfaNotEnabled_ReturnsBadRequest()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByIdAsync(TestUserId).Returns(user);
        _userManager.CheckPasswordAsync(user, "correct-password").Returns(true);

        IActionResult result = await _controller.Disable(
            new MfaDisableRequest("correct-password"), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.MfaNotEnabled.Code);
    }

    [Fact]
    public async Task Disable_WithValidPassword_ReturnsOkWithSucceeded()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        user.EnableMfa("totp", "encrypted-secret");
        _userManager.FindByIdAsync(TestUserId).Returns(user);
        _userManager.CheckPasswordAsync(user, "correct-password").Returns(true);
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);

        IActionResult result = await _controller.Disable(
            new MfaDisableRequest("correct-password"), CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("succeeded");
    }

    [Fact]
    public async Task Disable_OnSuccess_PublishesUserMfaDisabledEvent()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        user.EnableMfa("totp", "encrypted-secret");
        _userManager.FindByIdAsync(TestUserId).Returns(user);
        _userManager.CheckPasswordAsync(user, "correct-password").Returns(true);
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);

        await _controller.Disable(
            new MfaDisableRequest("correct-password"), CancellationToken.None);

        await _messageBus.Received(1).PublishAsync(
            Arg.Is<UserMfaDisabledEvent>(e =>
                e.UserId == Guid.Parse(TestUserId) &&
                e.TenantId == null));
    }

    [Fact]
    public async Task Disable_WithWrongPassword_DoesNotPublishEvent()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        user.EnableMfa("totp", "encrypted-secret");
        _userManager.FindByIdAsync(TestUserId).Returns(user);
        _userManager.CheckPasswordAsync(user, "wrong-password").Returns(false);

        await _controller.Disable(
            new MfaDisableRequest("wrong-password"), CancellationToken.None);

        await _messageBus.DidNotReceive().PublishAsync(
            Arg.Any<UserMfaDisabledEvent>());
    }
}
