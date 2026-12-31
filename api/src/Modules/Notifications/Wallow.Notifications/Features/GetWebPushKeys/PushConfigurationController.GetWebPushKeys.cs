using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Notifications.Api.Controllers;

public partial class PushConfigurationController
{
    /// <summary>
    /// List tenant Web Push signing key versions.
    /// </summary>
    /// <remarks>
    /// Requires PushConfigWrite in the current tenant. Returns key IDs, public keys, and current or retired
    /// flags without private keys or credentials. Returns an empty list when no valid Web Push configuration
    /// exists.
    /// </remarks>
    [HttpGet("web-push/keys")]
    [HasPermission(PermissionType.PushConfigWrite)]
    [ProducesResponseType(typeof(IReadOnlyList<Application.Channels.Push.Interfaces.WebPushKeyVersion>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetWebPushKeys(CancellationToken ct) => Ok(await webPushConfiguration.GetVersionsAsync(ct));
}
