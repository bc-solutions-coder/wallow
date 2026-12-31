using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Application.DTOs;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationClientsController
{
    /// <summary>Revoke all observability credentials for an organization client.</summary>
    /// <remarks>Requires OrganizationClientsManage. Returns pending revocation until gateway acknowledgement.</remarks>
    [HttpPost("{clientId}/observability/revoke")]
    [HasPermission(PermissionType.OrganizationClientsManage)]
    [EnableRateLimiting("registration")]
    [ProducesResponseType(typeof(TelemetryStatusDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<ActionResult<TelemetryStatusDto>> RevokeObservability(Guid orgId, string clientId, CancellationToken ct) =>
        RevokeTelemetryAsync(orgId, clientId, ct);
}
