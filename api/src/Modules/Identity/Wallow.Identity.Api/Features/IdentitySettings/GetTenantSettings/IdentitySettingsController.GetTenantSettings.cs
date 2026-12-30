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

public partial class IdentitySettingsController
{
    /// <summary>
    /// List resolved tenant Identity settings.
    /// </summary>
    /// <remarks>
    /// Requires the SystemSettings permission and resolved tenant context. Returns tenant overrides merged with
    /// registered defaults, including each setting source and available metadata.
    /// </remarks>
    [HttpGet("settings/tenant")]
    [HasPermission(PermissionType.SystemSettings)]
    [ProducesResponseType(typeof(IReadOnlyList<ResolvedSetting>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTenantSettings(CancellationToken cancellationToken)
    {
        Guid tenantId = tenantContext.TenantId.Value;

        IReadOnlyList<ResolvedSetting> settings = await settingsService.GetTenantSettingsAsync(tenantId, cancellationToken);
        return Result<IReadOnlyList<ResolvedSetting>>.Success(settings).ToActionResult();
    }
}
