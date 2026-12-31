using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Api.Settings;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Results;
using Wallow.Shared.Kernel.Settings;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageSettingsController
{
    /// <summary>
    /// Set a storage setting for the current user.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user in the current tenant. Creates or replaces one string-valued user override
    /// used by resolved configuration responses. Accepts registered storage keys and custom. keys; system. keys
    /// and unknown keys are rejected. This override does not raise or otherwise change enforced tenant upload
    /// limits.
    /// </remarks>
    [HttpPut("settings/user")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> UpsertUserSetting(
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
        await settingsService.UpdateUserSettingsAsync(tenantId, userId.Value, updates, cancellationToken);
        return NoContent();
    }
}
