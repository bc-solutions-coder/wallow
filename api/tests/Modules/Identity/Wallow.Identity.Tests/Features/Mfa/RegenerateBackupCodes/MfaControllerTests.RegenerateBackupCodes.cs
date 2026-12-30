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
    public async Task RegenerateBackupCodes_WithWrongPassword_ReturnsBadRequest()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByIdAsync(TestUserId).Returns(user);
        _userManager.CheckPasswordAsync(user, "wrong-password").Returns(false);

        IActionResult result = await _controller.RegenerateBackupCodes(
            new MfaRegenerateBackupCodesRequest("wrong-password"), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.MfaPasswordInvalid.Code);
    }

    [Fact]
    public async Task RegenerateBackupCodes_WithValidPassword_ReturnsNewCodes()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        user.EnableMfa("totp", "encrypted-secret");
        _userManager.FindByIdAsync(TestUserId).Returns(user);
        _userManager.CheckPasswordAsync(user, "correct-password").Returns(true);
        List<string> newCodes = ["newcode1", "newcode2", "newcode3"];
        _mfaService.GenerateBackupCodesAsync(Arg.Any<CancellationToken>()).Returns(newCodes);
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);

        IActionResult result = await _controller.RegenerateBackupCodes(
            new MfaRegenerateBackupCodesRequest("correct-password"), CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("newcode1");
    }

    [Fact]
    public async Task RegenerateBackupCodes_OnSuccess_PublishesUserMfaBackupCodesRegeneratedEvent()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        user.EnableMfa("totp", "encrypted-secret");
        _userManager.FindByIdAsync(TestUserId).Returns(user);
        _userManager.CheckPasswordAsync(user, "correct-password").Returns(true);
        List<string> newCodes = ["newcode1", "newcode2", "newcode3"];
        _mfaService.GenerateBackupCodesAsync(Arg.Any<CancellationToken>()).Returns(newCodes);
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);

        await _controller.RegenerateBackupCodes(
            new MfaRegenerateBackupCodesRequest("correct-password"), CancellationToken.None);

        await _messageBus.Received(1).PublishAsync(
            Arg.Is<UserMfaBackupCodesRegeneratedEvent>(e =>
                e.UserId == Guid.Parse(TestUserId) &&
                e.TenantId == null));
    }
}
