using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Results;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Fact]
    public async Task ResetPassword_UserNotFound_AnswersTokenInvalid()
    {
        _userManager.FindByEmailAsync("missing@test.com").Returns((WallowUser?)null);

        IActionResult result = await _controller.ResetPassword(
            new AccountResetPasswordRequest("missing@test.com", "token", "NewPass1!"));

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthTokenInvalid.Code);
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<PasswordChangedEvent>());
    }

    [Fact]
    public async Task ResetPassword_InvalidToken_AnswersTokenInvalidAndDoesNotPublish()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _userManager.ResetPasswordAsync(user, "bad-token", "NewPass1!")
            .Returns(IdentityResult.Failed(new IdentityError { Code = "InvalidToken" }));

        IActionResult result = await _controller.ResetPassword(
            new AccountResetPasswordRequest("test@test.com", "bad-token", "NewPass1!"));

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthTokenInvalid.Code);
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<PasswordChangedEvent>());
    }

    [Fact]
    public async Task ResetPassword_WeakPassword_AnswersValidationFailedWithThePolicySentence()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _userManager.ResetPasswordAsync(user, "valid-token", "password")
            .Returns(IdentityResult.Failed(new IdentityError { Code = "PasswordRequiresDigit", Description = "Passwords must have at least one digit ('0'-'9')." }));

        IActionResult result = await _controller.ResetPassword(
            new AccountResetPasswordRequest("test@test.com", "valid-token", "password"));

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(SharedErrors.ValidationFailed.Code);
        problem.Detail.Should().Be("Passwords must have at least one digit ('0'-'9').");
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<PasswordChangedEvent>());
    }

    [Fact]
    public async Task ResetPassword_Success_PublishesPasswordChangedEvent()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _userManager.ResetPasswordAsync(user, "valid-token", "NewPass1!")
            .Returns(IdentityResult.Success);

        IActionResult result = await _controller.ResetPassword(
            new AccountResetPasswordRequest("test@test.com", "valid-token", "NewPass1!"));

        result.Should().BeOfType<OkObjectResult>();
        await _messageBus.Received(1).PublishAsync(
            Arg.Is<PasswordChangedEvent>(e =>
                e.Email == "test@test.com" &&
                e.FirstName == "Test"));
    }
}
