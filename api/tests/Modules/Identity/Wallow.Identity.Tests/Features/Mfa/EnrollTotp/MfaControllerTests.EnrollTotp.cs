using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Wallow.Identity.Api.Controllers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;
using Wolverine;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class MfaControllerTests
{
    [Fact]
    public async Task EnrollTotp_ReturnsSecretAndQrUri()
    {
        _mfaService.GenerateEnrollmentSecretAsync(TestUserId, Arg.Any<CancellationToken>())
            .Returns(("JBSWY3DPEHPK3PXP", "otpauth://totp/Wallow:test@test.com?secret=JBSWY3DPEHPK3PXP"));

        IActionResult result = await _controller.EnrollTotp(CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("JBSWY3DPEHPK3PXP");
        json.Should().Contain("otpauth://");
    }

    [Fact]
    public async Task EnrollTotp_WithoutUserClaim_ReturnsUnauthorized()
    {
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) }
        };

        IActionResult result = await _controller.EnrollTotp(CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        problem.Code.Should().Be(IdentityErrors.MfaSessionMissing.Code);
    }
}
