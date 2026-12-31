using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Application.DTOs;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationClientsController
{
    /// <summary>Enable observability for an existing organization client.</summary>
    /// <remarks>Requires OrganizationClientsManage. Reveals a separate server ingestion credential once.
    /// Provisioning runs asynchronously; a temporary gateway outage does not fail this operation.</remarks>
    [HttpPost("{clientId}/observability")]
    [HasPermission(PermissionType.OrganizationClientsManage)]
    [EnableRateLimiting("registration")]
    [ProducesResponseType(typeof(TelemetryEnableResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TelemetryEnableResult>> EnableObservability(Guid orgId, string clientId, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(orgId, ct))
        {
            return NotFound();
        }

        TelemetryEnableResult? result = await clients.EnableTelemetryAsync(orgId, clientId, ct);
        return result is null ? NotFound() : Ok(result);
    }
}
