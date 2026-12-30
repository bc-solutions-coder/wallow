using System.Security.Claims;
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
using Wallow.Identity.Infrastructure.Options;
using Wallow.Identity.Infrastructure.Services;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Infrastructure.RateLimiting;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerEmailChangeTests
{
    [Fact]
    public async Task ChangeEmail_OnSuccess_ReturnsOkAndPublishesEvent()
    {
        WallowUser user = CreateTestUser();
        _userManager.FindByIdAsync(_userId.ToString()).Returns(user);
        _redisDb.StringIncrementAsync(Arg.Any<RedisKey>(), Arg.Any<long>(), Arg.Any<CommandFlags>()).Returns(1L);
        _userManager.GenerateChangeEmailTokenAsync(user, NewEmail).Returns("test-token");

        IActionResult result = await _controller.ChangeEmail(new ChangeEmailRequest(NewEmail));

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("\"succeeded\":true");

        await _messageBus.Received(1).PublishAsync(Arg.Is<UserEmailChangeRequestedEvent>(e =>
            e.UserId == _userId &&
            e.NewEmail == NewEmail));
    }

    [Fact]
    public async Task ChangeEmail_WhenSameEmail_AnswersEmailUnchanged()
    {
        WallowUser user = CreateTestUser();
        _userManager.FindByIdAsync(_userId.ToString()).Returns(user);

        IActionResult result = await _controller.ChangeEmail(new ChangeEmailRequest(TestEmail));

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthEmailUnchanged.Code);
    }

    [Fact]
    public async Task ChangeEmail_WhenRateLimited_Returns429()
    {
        WallowUser user = CreateTestUser();
        _userManager.FindByIdAsync(_userId.ToString()).Returns(user);
        // Simulate a fourth request against the three-request limit.
        _redisDb.StringIncrementAsync(Arg.Any<RedisKey>(), Arg.Any<long>(), Arg.Any<CommandFlags>()).Returns(4L);

        IActionResult result = await _controller.ChangeEmail(new ChangeEmailRequest(NewEmail));

        ObjectResult statusResult = result.Should().BeAssignableTo<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(429);
    }
}
