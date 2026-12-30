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
    public async Task DeleteUserSetting_WithValidKey_ReturnsNoContent()
    {
        _settingRegistry.IsCodeDefinedKey("identity.timezone").Returns(true);

        IActionResult result = await _controller.DeleteUserSetting("identity.timezone", CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _settingsService.Received(1).DeleteUserSettingsAsync(
            _tenantGuid,
            _userGuid,
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteUserSetting_WithSystemKey_ReturnsValidationError()
    {
        IActionResult result = await _controller.DeleteUserSetting("system.key", CancellationToken.None);

        result.Should().BeAssignableTo<ObjectResult>().Which
            .StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
    }

    [Fact]
    public async Task DeleteUserSetting_WhenNoUser_ReturnsUnauthorized()
    {
        _currentUserService.GetCurrentUserId().Returns((Guid?)null);
        _settingRegistry.IsCodeDefinedKey("custom.key").Returns(false);

        IActionResult result = await _controller.DeleteUserSetting("custom.key", CancellationToken.None);

        ObjectResult problem = result.Should().BeAssignableTo<ObjectResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }
}
