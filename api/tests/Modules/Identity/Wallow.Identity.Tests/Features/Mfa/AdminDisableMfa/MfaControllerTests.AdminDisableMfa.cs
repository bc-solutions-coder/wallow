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
    public async Task AdminDisableMfa_WhenUserNotFound_AnswersUserNotFound()
    {
        string targetUserId = Guid.NewGuid().ToString();
        _userManager.FindByIdAsync(targetUserId).Returns((WallowUser?)null);

        IActionResult result = await _controller.AdminDisableMfa(targetUserId, CancellationToken.None);

        ProblemResult problem = result.Should().BeOfType<ProblemResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        problem.Code.Should().Be(IdentityErrors.UserNotFound.Code);
    }

    [Fact]
    public async Task AdminDisableMfa_WhenUserFound_ReturnsOk()
    {
        WallowUser user = WallowUser.Create("Test", "User", "test@test.com", TimeProvider.System);
        user.EnableMfa("totp", "encrypted-secret");
        string targetUserId = user.Id.ToString();
        _userManager.FindByIdAsync(targetUserId).Returns(user);
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);

        IActionResult result = await _controller.AdminDisableMfa(targetUserId, CancellationToken.None);

        OkObjectResult ok = result.Should().BeOfType<OkObjectResult>().Subject;
        string json = System.Text.Json.JsonSerializer.Serialize(ok.Value);
        json.Should().Contain("succeeded");
    }
}
