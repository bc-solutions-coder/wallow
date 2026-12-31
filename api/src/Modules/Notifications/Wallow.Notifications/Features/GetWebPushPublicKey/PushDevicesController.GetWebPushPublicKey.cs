using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Api.Controllers;

public partial class PushDevicesController
{
    /// <summary>
    /// Get the current Web Push public key.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user and an organization tenant. Returns the current signing key ID and public
    /// key for browser subscription creation; private keys are never returned. Returns 409 when Web Push is
    /// disabled, unconfigured, or has no usable current key.
    /// </remarks>
    [HttpGet("web-push/public-key")]
    [ProducesResponseType(typeof(Application.Channels.Push.Interfaces.WebPushPublicKey), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> GetWebPushPublicKey(CancellationToken cancellationToken)
    {
        if (currentUserService.GetCurrentUserId() is null) { return this.Problem(SharedErrors.Unauthenticated); }
        _ = TenantScope.Require(tenantContext.TenantId);
        Application.Channels.Push.Interfaces.WebPushPublicKey? key = await webPushConfiguration.GetCurrentKeyAsync(cancellationToken);
        return key is null ? this.Problem(Domain.Errors.NotificationsErrors.WebPushUnavailable) : Ok(key);
    }
}
