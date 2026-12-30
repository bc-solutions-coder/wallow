using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class PushConfigurationController
{
    /// <summary>
    /// Retire a tenant Web Push signing key.
    /// </summary>
    /// <remarks>
    /// Requires PushConfigWrite in the current tenant. Removes the private key and disables delivery for
    /// subscriptions bound to this key. Retiring the current key also leaves no current key for new
    /// subscriptions until another rotation. Returns 404 if the key or a valid configuration cannot be found.
    /// </remarks>
    [HttpDelete("web-push/keys/{keyId}")]
    [HasPermission(PermissionType.PushConfigWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RetireWebPushKey(string keyId, CancellationToken ct)
    {
        bool retired = await webPushConfiguration.RetireAsync(keyId, ct);
        return retired ? NoContent() : Result.Failure(Domain.Errors.NotificationsErrors.TenantPushConfigurationNotFound).ToActionResult();
    }
}
