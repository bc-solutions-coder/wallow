using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Application.DTOs;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationClientsController
{
    /// <summary>Disable new telemetry collection while preserving stored history.</summary>
    /// <remarks>Requires OrganizationClientsManage. Revokes ingestion when the gateway acknowledges the change.</remarks>
    [HttpPost("{clientId}/observability/disable")]
    [HasPermission(PermissionType.OrganizationClientsManage)]
    [EnableRateLimiting("registration")]
    [ProducesResponseType(typeof(TelemetryStatusDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TelemetryStatusDto>> DisableObservability(Guid orgId, string clientId, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(orgId, ct)) { return NotFound(); }
        TelemetryStatusDto? result = await clients.RevokeTelemetryAsync(orgId, clientId, ct);
        return result is null ? NotFound() : Ok(result);
    }
}
