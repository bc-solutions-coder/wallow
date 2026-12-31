using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class AccountControllerAdditionalTests
{
    [Fact]
    public async Task VerifyOtp_Failure_AnswersOtpInvalid()
    {
        _passwordlessService.ValidateOtpAsync("test@test.com", "000000", Arg.Any<CancellationToken>())
            .Returns(Result.Failure<IdentityMailClaim>(IdentityErrors.AuthOtpInvalid));

        IActionResult result = await _controller.VerifyOtp(
            new VerifyOtpRequest("test@test.com", "000000"), CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.AuthOtpInvalid.Code);
    }

    [Fact]
    public async Task VerifyOtp_Success_ReturnsOkWithEmail()
    {
        _passwordlessService.ValidateOtpAsync("test@test.com", "123456", Arg.Any<CancellationToken>())
            .Returns(Result.Success(new IdentityMailClaim(Guid.NewGuid(), Guid.NewGuid(), "test@test.com", "private-stamp")));

        IActionResult result = await _controller.VerifyOtp(
            new VerifyOtpRequest("test@test.com", "123456"), CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("test@test.com").And.NotContain("private-stamp");
    }
}
