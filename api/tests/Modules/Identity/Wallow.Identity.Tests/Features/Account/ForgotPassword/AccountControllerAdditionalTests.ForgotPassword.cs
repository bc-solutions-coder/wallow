using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Fact]
    public async Task ForgotPassword_WithUnconfirmedEmail_ReturnsOkWithoutGeneratingToken()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _userManager.IsEmailConfirmedAsync(user).Returns(false);

        IActionResult result = await _controller.ForgotPassword(
            new AccountForgotPasswordRequest("test@test.com"));

        result.Should().BeOfType<OkObjectResult>();
        await _userManager.DidNotReceive().GeneratePasswordResetTokenAsync(Arg.Any<WallowUser>());
    }

    [Fact]
    public async Task ForgotPassword_UserNotFound_ReturnsOkToPreventEnumeration()
    {
        _userManager.FindByEmailAsync("ghost@test.com").Returns((WallowUser?)null);

        IActionResult result = await _controller.ForgotPassword(
            new AccountForgotPasswordRequest("ghost@test.com"));

        result.Should().BeOfType<OkObjectResult>();
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<PasswordResetRequestedEvent>());
    }

    [Fact]
    public async Task ForgotPassword_UserFoundWithConfirmedEmail_PublishesPasswordResetEvent()
    {
        WallowUser user = WallowUser.Create("Test", "User", "confirmed@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("confirmed@test.com").Returns(user);
        _userManager.IsEmailConfirmedAsync(user).Returns(true);
        _userManager.GeneratePasswordResetTokenAsync(user).Returns("reset-token-123");

        IActionResult result = await _controller.ForgotPassword(
            new AccountForgotPasswordRequest("confirmed@test.com"));

        result.Should().BeOfType<OkObjectResult>();
        await _mail.Received(1).RecordAsync(
            Arg.Is<PasswordResetRequestedEvent>(e =>
                e.Email == "confirmed@test.com" &&
                e.ResetToken == "reset-token-123" &&
                e.ResetUrl.Contains("reset-password")), user, "reset-token-123");
        await _messageBus.Received(1).PublishAsync(Arg.Is<PasswordResetRequestedEvent>(
            e => e.ResetUrl.Length == 0 && e.ResetToken.Length == 0));
    }
}
