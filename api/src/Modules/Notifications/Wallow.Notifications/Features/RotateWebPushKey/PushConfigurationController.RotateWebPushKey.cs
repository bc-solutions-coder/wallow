using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class PushConfigurationController
{
    /// <summary>
    /// Create a new current Web Push signing key.
    /// </summary>
    /// <remarks>
    /// Requires PushConfigWrite in the current tenant and a valid VAPID contact subject. Returns the new key ID
    /// and public key, retaining previous nonretired keys for existing subscriptions. Rotation preserves the
    /// configuration's enabled state; private keys are never returned.
    /// </remarks>
    /// <param name="request">VAPID subject as a mailto address or an HTTPS URI.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpPost("web-push/keys")]
    [HasPermission(PermissionType.PushConfigWrite)]
    [ProducesResponseType(typeof(Application.Channels.Push.Interfaces.WebPushPublicKey), StatusCodes.Status200OK)]
    public async Task<IActionResult> RotateWebPushKey([FromBody] RotateWebPushKeyRequest request, CancellationToken ct)
    {
        Application.Channels.Push.Interfaces.WebPushPublicKey? key = await webPushConfiguration.RotateAsync(request.Subject, ct);
        return key is null ? Result.Failure(Domain.Errors.NotificationsErrors.WebPushInvalidConfiguration).ToActionResult() : Ok(key);
    }
}
