using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Fact]
    public async Task VerifyEmail_UserNotFound_AnswersTokenInvalid()
    {
        _userManager.FindByEmailAsync("nobody@test.com").Returns((WallowUser?)null);

        IActionResult result = await _controller.VerifyEmail("nobody@test.com", "token");

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthTokenInvalid.Code);
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<EmailVerifiedEvent>());
    }

    [Fact]
    public async Task VerifyEmail_InvalidToken_AnswersTokenInvalidAndDoesNotPublish()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _userManager.ConfirmEmailAsync(user, "bad-token")
            .Returns(IdentityResult.Failed(new IdentityError { Code = "InvalidToken" }));

        IActionResult result = await _controller.VerifyEmail("test@test.com", "bad-token");

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthTokenInvalid.Code);
        await _messageBus.DidNotReceive().PublishAsync(Arg.Any<EmailVerifiedEvent>());
    }

    [Fact]
    public async Task VerifyEmail_Success_PublishesEmailVerifiedEvent()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        _userManager.FindByEmailAsync("test@test.com").Returns(user);
        _userManager.ConfirmEmailAsync(user, "valid-token")
            .Returns(IdentityResult.Success);

        IActionResult result = await _controller.VerifyEmail("test@test.com", "valid-token");

        result.Should().BeOfType<OkObjectResult>();
        await _messageBus.Received(1).PublishAsync(
            Arg.Is<EmailVerifiedEvent>(e =>
                e.Email == "test@test.com" &&
                e.FirstName == "Test" &&
                e.LastName == "User"));
    }
}
