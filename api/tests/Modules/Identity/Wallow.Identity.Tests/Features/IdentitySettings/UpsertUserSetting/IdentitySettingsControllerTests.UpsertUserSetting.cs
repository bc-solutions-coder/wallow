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
    public async Task UpsertUserSetting_WithValidKey_ReturnsNoContent()
    {
        SettingUpdateRequest request = new("identity.theme", "dark");
        _settingRegistry.IsCodeDefinedKey("identity.theme").Returns(true);

        IActionResult result = await _controller.UpsertUserSetting(request, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        await _settingsService.Received(1).UpdateUserSettingsAsync(
            _tenantGuid,
            _userGuid,
            Arg.Any<IReadOnlyList<SettingUpdate>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpsertUserSetting_WithSystemKey_ReturnsValidationError()
    {
        SettingUpdateRequest request = new("system.internal", "value");

        IActionResult result = await _controller.UpsertUserSetting(request, CancellationToken.None);

        result.Should().BeAssignableTo<ObjectResult>().Which
            .StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
    }

    [Fact]
    public async Task UpsertUserSetting_WhenNoUser_ReturnsUnauthorized()
    {
        _currentUserService.GetCurrentUserId().Returns((Guid?)null);
        SettingUpdateRequest request = new("custom.key", "value");

        IActionResult result = await _controller.UpsertUserSetting(request, CancellationToken.None);

        ObjectResult problem = result.Should().BeAssignableTo<ObjectResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }
}
