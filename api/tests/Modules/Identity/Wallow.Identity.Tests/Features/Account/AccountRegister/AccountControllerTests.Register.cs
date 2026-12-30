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
    public async Task Register_WithMismatchedPasswords_ReturnsBadRequest()
    {
        IActionResult result = await _controller.Register(
            new AccountRegisterRequest("test@test.com", "Password1!", "DifferentPassword1!"));

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthPasswordsDoNotMatch.Code);
    }

    [Fact]
    public async Task Register_WithDuplicateEmail_AnswersEmailTaken()
    {
        _userManager.CreateAsync(Arg.Any<WallowUser>(), "Password1!")
            .Returns(IdentityResult.Failed(new IdentityError { Code = "DuplicateEmail", Description = "Email taken" }));

        IActionResult result = await _controller.Register(
            new AccountRegisterRequest("test@test.com", "Password1!", "Password1!"));

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        problem.Code.Should().Be(IdentityErrors.AuthEmailTaken.Code);
    }

    [Fact]
    public async Task Register_WithValidData_ReturnsOk()
    {
        _userManager.CreateAsync(Arg.Any<WallowUser>(), "Password1!")
            .Returns(IdentityResult.Success);
        _userManager.GenerateEmailConfirmationTokenAsync(Arg.Any<WallowUser>())
            .Returns("token123");

        IActionResult result = await _controller.Register(
            new AccountRegisterRequest("test@test.com", "Password1!", "Password1!"));

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("succeeded");
    }
}
