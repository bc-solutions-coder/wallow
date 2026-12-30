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
