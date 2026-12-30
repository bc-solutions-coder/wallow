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
    /// Set an Identity setting override for the tenant.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user, the SystemSettings permission, and resolved tenant context. Creates or
    /// replaces one tenant override using a registered Identity key or a custom. key and a string value. System keys
    /// and unknown keys are rejected; success returns no content.
    /// </remarks>
    [HttpPut("settings/tenant")]
    [HasPermission(PermissionType.SystemSettings)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> UpsertTenantSetting(
        [FromBody] SettingUpdateRequest request,
        CancellationToken cancellationToken)
    {
        Result validation = ValidateSettingKey(request.Key);
        if (!validation.IsSuccess)
        {
            return validation.ToActionResult();
        }

        Guid tenantId = tenantContext.TenantId.Value;
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        List<SettingUpdate> updates = [new SettingUpdate(request.Key, request.Value)];
        await settingsService.UpdateTenantSettingsAsync(tenantId, updates, userId.Value, cancellationToken);
        return NoContent();
    }
}
