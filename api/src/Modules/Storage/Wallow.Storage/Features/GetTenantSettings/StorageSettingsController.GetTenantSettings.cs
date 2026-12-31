using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;
using Wallow.Shared.Kernel.Settings;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageSettingsController
{
    /// <summary>
    /// Get resolved tenant storage settings.
    /// </summary>
    /// <remarks>
    /// Requires StorageWrite in the current tenant. Returns tenant overrides merged with registered defaults,
    /// including each value's source and descriptive metadata. User overrides are excluded.
    /// </remarks>
    [HttpGet("settings/tenant")]
    [HasPermission(PermissionType.StorageWrite)]
    [ProducesResponseType(typeof(IReadOnlyList<ResolvedSetting>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTenantSettings(CancellationToken cancellationToken)
    {
        Guid tenantId = tenantContext.TenantId.Value;

        IReadOnlyList<ResolvedSetting> settings = await settingsService.GetTenantSettingsAsync(tenantId, cancellationToken);
        return Result<IReadOnlyList<ResolvedSetting>>.Success(settings).ToActionResult();
    }
}
