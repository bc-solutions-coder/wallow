using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Kernel.Settings;

namespace Wallow.Identity.Tests.Api.Controllers;

public partial class IdentitySettingsControllerTests
{
    [Fact]
    public async Task GetTenantSettings_ReturnsOkWithSettings()
    {
        List<ResolvedSetting> settings =
        [
            new("identity.timezone", "UTC", "default", "Timezone", "The timezone", "UTC")
        ];
        _settingsService.GetTenantSettingsAsync(_tenantGuid, Arg.Any<CancellationToken>())
            .Returns(settings);

        IActionResult result = await _controller.GetTenantSettings(CancellationToken.None);

        result.Should().BeOfType<OkObjectResult>();
    }
}
