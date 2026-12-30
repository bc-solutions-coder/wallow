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
    public async Task VerifyMagicLink_Failure_AnswersTheServiceError()
    {
        _passwordlessService.ValidateMagicLinkAsync("invalid-token", Arg.Any<CancellationToken>())
            .Returns(Result.Failure<string>(IdentityErrors.AuthTokenExpired));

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
            .Returns(Result.Success("test@test.com"));

        IActionResult result = await _controller.VerifyMagicLink("valid-token", false, CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("test@test.com");
    }
}
