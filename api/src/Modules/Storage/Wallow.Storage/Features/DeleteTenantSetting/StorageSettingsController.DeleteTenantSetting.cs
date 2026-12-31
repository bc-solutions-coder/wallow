using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageSettingsController
{
    /// <summary>
    /// Remove a tenant storage setting override.
    /// </summary>
    /// <remarks>
    /// Requires StorageWrite and an authenticated user in the current tenant. Removes the named override so the
    /// registered default applies where one exists; user overrides remain in place. Returns no content even when
    /// no override exists, but rejects system. keys and unknown keys.
    /// </remarks>
    /// <param name="key">Registered storage key or a key beginning with custom.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpDelete("settings/tenant")]
    [HasPermission(PermissionType.StorageWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteTenantSetting(
        [FromQuery] string key,
        CancellationToken cancellationToken)
    {
        Result validation = ValidateSettingKey(key);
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

        List<string> keys = [key];
        await settingsService.DeleteTenantSettingsAsync(tenantId, keys, userId.Value, cancellationToken);
        return NoContent();
    }
}
