using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Errors;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Register_PendingAccountRequiresItsExistingMethodToReissueVerification(
        bool hasPassword, bool credentialMatches)
    {
        WallowUser existing = WallowUser.Create("Existing", "User", "person@test.com", TimeProvider.System);
        string password = "ExamplePassword1!";
        _userManager.CreateAsync(Arg.Any<WallowUser>(), password)
            .Returns(IdentityResult.Failed(new IdentityError { Code = "DuplicateEmail" }));
        _userManager.CreateAsync(Arg.Any<WallowUser>())
            .Returns(IdentityResult.Failed(new IdentityError { Code = "DuplicateUserName" }));
        _userManager.FindByEmailAsync(existing.Email!).Returns(existing);
        _userManager.HasPasswordAsync(existing).Returns(hasPassword);
        _userManager.CheckPasswordAsync(existing, password).Returns(credentialMatches);
        _userManager.GenerateEmailConfirmationTokenAsync(existing).Returns("replacement");

        IActionResult result = await _controller.Register(new AccountRegisterRequest(
            existing.Email!, password, password, LoginMethod: hasPassword ? null : "passwordless", ReturnUrl: "/untrusted"));

        if (credentialMatches)
        {
            result.Should().BeOfType<OkObjectResult>();
            await _mail.Received(1).RecordAsync(Arg.Is<EmailVerificationRequestedEvent>(e =>
                e.UserId == existing.Id && !e.VerifyUrl.Contains("returnUrl", StringComparison.Ordinal)),
                existing, "replacement");
        }
        else
        {
            result.Should().BeOfType<ProblemResult>();
            await _userManager.DidNotReceive().GenerateEmailConfirmationTokenAsync(existing);
        }
        await _userManager.DidNotReceive().UpdateAsync(existing);
    }

    [Fact]
    public async Task Register_WithDuplicateUserName_AnswersEmailTaken()
    {
        _userManager.CreateAsync(Arg.Any<WallowUser>(), "Password1!")
            .Returns(IdentityResult.Failed(new IdentityError { Code = "DuplicateUserName", Description = "Username taken" }));

        IActionResult result = await _controller.Register(
            new AccountRegisterRequest("test@test.com", "Password1!", "Password1!"));

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        problem.Code.Should().Be(IdentityErrors.AuthEmailTaken.Code);
    }

    [Fact]
    public async Task Register_WithPasswordPolicyError_AnswersValidationFailedWithThePolicySentence()
    {
        _userManager.CreateAsync(Arg.Any<WallowUser>(), "weak")
            .Returns(IdentityResult.Failed(new IdentityError { Code = "PasswordTooShort", Description = "Password too short" }));

        IActionResult result = await _controller.Register(
            new AccountRegisterRequest("test@test.com", "weak", "weak"));

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(SharedErrors.ValidationFailed.Code);
        problem.Detail.Should().Be("Password too short");
    }

    [Fact]
    public async Task Register_WithAnotherIdentityError_AnswersValidationFailedWithoutEchoingTheInput()
    {
        _userManager.CreateAsync(Arg.Any<WallowUser>(), "Password1!")
            .Returns(IdentityResult.Failed(new IdentityError
            {
                Code = "InvalidUserName",
                Description = "Username 'o'neil@test.com' is invalid, can only contain letters or digits."
            }));

        IActionResult result = await _controller.Register(
            new AccountRegisterRequest("o'neil@test.com", "Password1!", "Password1!"));

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(SharedErrors.ValidationFailed.Code);
        problem.Detail.Should().Be(SharedErrors.ValidationFailed.DefaultMessage);
    }
}
