using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Api.Settings;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Results;
using Wallow.Shared.Kernel.Services;
using Wallow.Shared.Kernel.Settings;

namespace Wallow.Identity.Api.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity")]
[Authorize]
[Tags("Identity Settings")]
[Produces("application/json")]
public partial class IdentitySettingsController(
    [FromKeyedServices("identity")] ISettingsService settingsService,
    [FromKeyedServices("identity")] ISettingRegistry settingRegistry,
    ITenantContext tenantContext,
    ICurrentUserService currentUserService) : ControllerBase
{
    private Result ValidateSettingKey(string key)
    {
        return SettingKeyValidator.Validate(key, settingRegistry).ToResult(key);
    }
}
