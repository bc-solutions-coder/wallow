using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Notifications.Api.Contracts.Push;
using Wallow.Notifications.Application.Channels.Push.Commands.UpsertTenantPushConfig;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Notifications.Api.Controllers;

public partial class PushConfigurationController
{
    /// <summary>
    /// Set tenant push provider credentials.
    /// </summary>
    /// <remarks>
    /// Requires PushConfigWrite in the current tenant. Creates a configuration for the specified platform or
    /// replaces its credentials while preserving an existing enabled state. Credentials are encrypted for
    /// storage and are not returned. Web Push replacements must preserve signing key history and cannot remove
    /// or reactivate retired keys.
    /// </remarks>
    [HttpPut]
    [HasPermission(PermissionType.PushConfigWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> UpsertTenantPushConfig(
        [FromBody] UpsertTenantPushConfigRequest request,
        CancellationToken ct)
    {
        TenantId tenantId = tenantContext.TenantId;

        Result result = await bus.InvokeAsync<Result>(
            new UpsertTenantPushConfigCommand(tenantId, request.Platform, request.Credentials), ct);

        return result.ToNoContentResult();
    }
}
