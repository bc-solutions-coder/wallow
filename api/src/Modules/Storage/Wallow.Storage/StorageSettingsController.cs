using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Api.Settings;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Results;
using Wallow.Shared.Kernel.Services;
using Wallow.Shared.Kernel.Settings;

namespace Wallow.Storage.Api.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/storage")]
[Authorize]
[Tags("Storage Settings")]
[Produces("application/json")]
public partial class StorageSettingsController(
    [FromKeyedServices("storage")] ISettingsService settingsService,
    [FromKeyedServices("storage")] ISettingRegistry settingRegistry,
    ITenantContext tenantContext,
    ICurrentUserService currentUserService) : ControllerBase
{
    private Result ValidateSettingKey(string key)
    {
        return SettingKeyValidator.Validate(key, settingRegistry).ToResult(key);
    }
}
