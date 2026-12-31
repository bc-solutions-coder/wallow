using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Fact]
    public async Task SendMagicLink_Throttled_AnswersRateLimitProblemWithRetryAfter()
    {
        _passwordlessService.SendMagicLinkAsync("test@test.com", Arg.Any<CancellationToken>(), Arg.Any<string?>(), Arg.Any<string?>())
            .Returns(Result.Failure(new Error(SharedErrors.RateLimitExceeded, retryAfter: TimeSpan.FromMinutes(15))));

        IActionResult result = await _controller.SendMagicLink(
            new SendMagicLinkRequest("test@test.com"), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status429TooManyRequests);
        problem.Code.Should().Be(SharedErrors.RateLimitExceeded.Code);
        problem.RetryAfter.Should().Be(TimeSpan.FromMinutes(15));
    }

    [Fact]
    public async Task SendMagicLink_Success_ReturnsOk()
    {
        _passwordlessService.SendMagicLinkAsync("test@test.com", Arg.Any<CancellationToken>(), Arg.Any<string?>(), Arg.Any<string?>())
            .Returns(Result.Success());

        IActionResult result = await _controller.SendMagicLink(
            new SendMagicLinkRequest("test@test.com"), CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("true");
    }
}
