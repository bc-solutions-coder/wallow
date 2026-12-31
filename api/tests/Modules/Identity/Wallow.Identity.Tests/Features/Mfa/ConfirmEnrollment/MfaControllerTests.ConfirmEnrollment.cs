using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class MfaControllerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfirmEnrollment_WithOnlyExternalPartialCookie_UpgradesOnlyAfterValidCode(bool valid)
    {
        _controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
        WallowUser user = WallowUser.Create("Test", "User", "test@example.com", TimeProvider.System);
        string userId = user.Id.ToString();
        MfaPartialAuthPayload partial = new(userId, user.Email!, "external:Provider", false, TimeProvider.System.GetUtcNow());
        _mfaPartialAuthService.ValidatePartialCookieAsync(Arg.Any<CancellationToken>()).Returns(partial);
        _mfaService.ValidateTotpAsync("secret", "123456", Arg.Any<CancellationToken>()).Returns(valid);
        _userManager.FindByIdAsync(userId).Returns(user);
        _mfaService.GenerateBackupCodesAsync(Arg.Any<CancellationToken>()).Returns(new List<string> { "code1" });
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);

        IActionResult result = await _controller.ConfirmEnrollment(
            new MfaConfirmRequest("secret", "123456"), CancellationToken.None);

        if (!valid)
        {
            result.Should().BeOfType<ProblemResult>().Subject.Code.Should().Be(IdentityErrors.MfaCodeInvalid.Code);
            await _mfaPartialAuthService.DidNotReceive().UpgradeToFullAuthAsync(
                Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
            return;
        }

        result.Should().BeOfType<OkObjectResult>();
        await _mfaPartialAuthService.Received(1).UpgradeToFullAuthAsync(userId, false, CancellationToken.None);
    }

    [Fact]
    public async Task ConfirmEnrollment_WithInvalidCode_ReturnsBadRequest()
    {
        _mfaService.ValidateTotpAsync("secret", "000000", Arg.Any<CancellationToken>())
            .Returns(false);

        IActionResult result = await _controller.ConfirmEnrollment(
            new MfaConfirmRequest("secret", "000000"), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.MfaCodeInvalid.Code);
    }

    [Fact]
    public async Task ConfirmEnrollment_WithUserNotFound_AnswersUserNotFound()
    {
        _mfaService.ValidateTotpAsync("secret", "123456", Arg.Any<CancellationToken>())
            .Returns(true);
        _userManager.FindByIdAsync(TestUserId).Returns((WallowUser?)null);

        IActionResult result = await _controller.ConfirmEnrollment(
            new MfaConfirmRequest("secret", "123456"), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        problem.Code.Should().Be(IdentityErrors.UserNotFound.Code);
    }

    [Fact]
    public async Task ConfirmEnrollment_WithUpdateFailure_AnswersUpdateFailed()
    {
        _mfaService.ValidateTotpAsync("secret", "123456", Arg.Any<CancellationToken>())
            .Returns(true);
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByIdAsync(TestUserId).Returns(user);
        _mfaService.GenerateBackupCodesAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "code1", "code2" });
        _userManager.UpdateAsync(user)
            .Returns(IdentityResult.Failed(new IdentityError { Code = "Error" }));

        IActionResult result = await _controller.ConfirmEnrollment(
            new MfaConfirmRequest("secret", "123456"), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        problem.Code.Should().Be(IdentityErrors.MfaUpdateFailed.Code);
    }

    [Fact]
    public async Task ConfirmEnrollment_WithValidCode_ReturnsOkWithBackupCodes()
    {
        _mfaService.ValidateTotpAsync("secret", "123456", Arg.Any<CancellationToken>())
            .Returns(true);
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByIdAsync(TestUserId).Returns(user);
        List<string> backupCodes = ["code1", "code2", "code3"];
        _mfaService.GenerateBackupCodesAsync(Arg.Any<CancellationToken>())
            .Returns(backupCodes);
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);

        IActionResult result = await _controller.ConfirmEnrollment(
            new MfaConfirmRequest("secret", "123456"), CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("succeeded");
        json.Should().Contain("code1");
    }

    [Fact]
    public async Task ConfirmEnrollment_OnSuccess_PublishesUserMfaEnabledEvent()
    {
        _mfaService.ValidateTotpAsync("secret", "123456", Arg.Any<CancellationToken>())
            .Returns(true);
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByIdAsync(TestUserId).Returns(user);
        _mfaService.GenerateBackupCodesAsync(Arg.Any<CancellationToken>())
            .Returns(new List<string> { "code1", "code2" });
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);

        await _controller.ConfirmEnrollment(
            new MfaConfirmRequest("secret", "123456"), CancellationToken.None);

        await _messageBus.Received(1).PublishAsync(
            Arg.Is<UserMfaEnabledEvent>(e =>
                e.UserId == Guid.Parse(TestUserId) &&
                e.TenantId == null));
    }
}
