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
    /// Remove an Identity setting override for the user.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user and resolved tenant context. Removes the user override so resolution falls back
    /// to the tenant value or registered default. Registered Identity keys and custom. keys are accepted; system keys
    /// and unknown keys are rejected.
    /// </remarks>
    /// <param name="key">Registered Identity setting key or custom. key whose override is removed.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpDelete("settings/user")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteUserSetting(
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
        await settingsService.DeleteUserSettingsAsync(tenantId, userId.Value, keys, cancellationToken);
        return NoContent();
    }
}
