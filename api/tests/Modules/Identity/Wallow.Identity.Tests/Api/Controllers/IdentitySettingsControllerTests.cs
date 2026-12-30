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
    private static readonly Guid _tenantGuid = Guid.NewGuid();
    private static readonly Guid _userGuid = Guid.NewGuid();

    private readonly ISettingsService _settingsService;
    private readonly ISettingRegistry _settingRegistry;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IdentitySettingsController _controller;

    public IdentitySettingsControllerTests()
    {
        _settingsService = Substitute.For<ISettingsService>();
        _settingRegistry = Substitute.For<ISettingRegistry>();
        _tenantContext = Substitute.For<ITenantContext>();
        _currentUserService = Substitute.For<ICurrentUserService>();

        _tenantContext.TenantId.Returns(new TenantId(_tenantGuid));
        _currentUserService.GetCurrentUserId().Returns(_userGuid);

        // Resolve the fixture services with the identity module key.
        ServiceCollection services = new ServiceCollection();
        services.AddKeyedSingleton("identity", _settingsService);
        services.AddKeyedSingleton("identity", _settingRegistry);
        ServiceProvider provider = services.BuildServiceProvider();

        _controller = new IdentitySettingsController(
            provider.GetRequiredKeyedService<ISettingsService>("identity"),
            provider.GetRequiredKeyedService<ISettingRegistry>("identity"),
            _tenantContext,
            _currentUserService);

        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, _userGuid.ToString()),
                }, "TestAuth"))
            }
        };
    }
}
