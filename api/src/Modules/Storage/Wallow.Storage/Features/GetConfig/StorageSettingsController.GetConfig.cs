using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Results;
using Wallow.Shared.Kernel.Settings;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageSettingsController
{
    /// <summary>
    /// Get resolved storage configuration.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user in the current tenant. Returns a key-value map using user overrides first,
    /// then tenant overrides, then registered defaults. Upload enforcement ignores user overrides and uses
    /// tenant limits, so this map can differ from the limits enforced for uploads.
    /// </remarks>
    [HttpGet("config")]
    [ProducesResponseType(typeof(ResolvedSettingsConfig), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetConfig(CancellationToken cancellationToken)
    {
        Guid tenantId = tenantContext.TenantId.Value;
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        ResolvedSettingsConfig config = await settingsService.GetConfigAsync(tenantId, userId.Value, cancellationToken);
        return Result<ResolvedSettingsConfig>.Success(config).ToActionResult();
    }
}
