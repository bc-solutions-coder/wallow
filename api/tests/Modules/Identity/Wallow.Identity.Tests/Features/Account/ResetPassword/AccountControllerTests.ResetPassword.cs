using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerTests
{
    [Fact]
    public async Task ResetPassword_WithUnknownUser_ReturnsBadRequest()
    {
        _userManager.FindByEmailAsync("unknown@test.com").Returns((WallowUser?)null);

        IActionResult result = await _controller.ResetPassword(
            new AccountResetPasswordRequest("unknown@test.com", "token", "NewPassword1!"));

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthTokenInvalid.Code);
    }

    [Fact]
    public async Task ResetPassword_WithInvalidToken_ReturnsBadRequest()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _userManager.ResetPasswordAsync(user, "bad-token", "NewPassword1!")
            .Returns(IdentityResult.Failed(new IdentityError { Code = "InvalidToken" }));

        IActionResult result = await _controller.ResetPassword(
            new AccountResetPasswordRequest("test@test.com", "bad-token", "NewPassword1!"));

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthTokenInvalid.Code);
    }

    [Fact]
    public async Task ResetPassword_WithValidToken_ReturnsOk()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _userManager.ResetPasswordAsync(user, "valid-token", "NewPassword1!")
            .Returns(IdentityResult.Success);

        IActionResult result = await _controller.ResetPassword(
            new AccountResetPasswordRequest("test@test.com", "valid-token", "NewPassword1!"));

        result.Should().BeOfType<OkObjectResult>();
    }
}
