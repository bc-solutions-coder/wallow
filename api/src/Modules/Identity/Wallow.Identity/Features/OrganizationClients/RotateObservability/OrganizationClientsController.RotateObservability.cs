using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Application.DTOs;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationClientsController
{
    /// <summary>Rotate an observability credential with a 24-hour overlap after acknowledgement.</summary>
    /// <remarks>Requires OrganizationClientsManage. Reveals the replacement secret once.</remarks>
    [HttpPost("{clientId}/observability/rotate")]
    [HasPermission(PermissionType.OrganizationClientsManage)]
    [EnableRateLimiting("registration")]
    [ProducesResponseType(typeof(TelemetryEnableResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TelemetryEnableResult>> RotateObservability(Guid orgId, string clientId, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(orgId, ct)) { return NotFound(); }
        TelemetryEnableResult? result = await clients.RotateTelemetryAsync(orgId, clientId, ct);
        return result is null ? NotFound() : Ok(result);
    }
}
