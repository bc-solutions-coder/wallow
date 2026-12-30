using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Domain.Entities;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerTests
{
    [Fact]
    public async Task ForgotPassword_WithUnknownEmail_ReturnsOk()
    {
        _userManager.FindByEmailAsync("unknown@test.com").Returns((WallowUser?)null);

        IActionResult result = await _controller.ForgotPassword(
            new AccountForgotPasswordRequest("unknown@test.com"));

        result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task ForgotPassword_WithValidEmail_ReturnsOk()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _userManager.IsEmailConfirmedAsync(user).Returns(true);
        _userManager.GeneratePasswordResetTokenAsync(user).Returns("reset-token");

        IActionResult result = await _controller.ForgotPassword(
            new AccountForgotPasswordRequest("test@test.com"));

        result.Should().BeOfType<OkObjectResult>();
    }
}
