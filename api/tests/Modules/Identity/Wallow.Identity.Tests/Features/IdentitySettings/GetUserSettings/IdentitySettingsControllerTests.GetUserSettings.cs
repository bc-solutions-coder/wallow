using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Api.Controllers;
using Wallow.Shared.Api.Settings;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Services;
using Wallow.Shared.Kernel.Settings;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class IdentitySettingsControllerTests
{
    [Fact]
    public async Task GetUserSettings_WithValidUser_ReturnsOk()
    {
        List<ResolvedSetting> settings = [];
        _settingsService.GetUserSettingsAsync(_tenantGuid, _userGuid, Arg.Any<CancellationToken>())
            .Returns(settings);

        IActionResult result = await _controller.GetUserSettings(CancellationToken.None);

        result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task GetUserSettings_WhenNoUser_ReturnsUnauthorized()
    {
        _currentUserService.GetCurrentUserId().Returns((Guid?)null);

        IActionResult result = await _controller.GetUserSettings(CancellationToken.None);

        ObjectResult problem = result.Should().BeAssignableTo<ObjectResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }
}
