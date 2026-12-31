using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Fact]
    public async Task VerifyMagicLink_Failure_AnswersTheServiceError()
    {
        _passwordlessService.ValidateMagicLinkAsync("invalid-token", Arg.Any<CancellationToken>())
            .Returns(Result.Failure<IdentityMailClaim>(IdentityErrors.AuthTokenExpired));

        IActionResult result = await _controller.VerifyMagicLink("invalid-token", false, CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.Code.Should().Be(IdentityErrors.AuthTokenExpired.Code);
        problem.Detail.Should().Be(IdentityErrors.AuthTokenExpired.DefaultMessage);
    }

    [Fact]
    public async Task VerifyMagicLink_Success_ReturnsOkWithEmail()
    {
        _passwordlessService.ValidateMagicLinkAsync("valid-token", Arg.Any<CancellationToken>())
            .Returns(Result.Success(new IdentityMailClaim(Guid.NewGuid(), Guid.NewGuid(), "test@test.com", "private-stamp")));

        IActionResult result = await _controller.VerifyMagicLink("valid-token", false, CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("test@test.com").And.NotContain("private-stamp");
    }
}
