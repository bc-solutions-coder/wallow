using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationClientsController
{
    /// <summary>
    /// Reinstate an organization client.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationClientsManage. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Lifts the client suspension
    /// imposed by its organization and returns its status. Revoked tokens stay revoked, and platform or organization
    /// restrictions still apply.
    /// </remarks>
    [HttpPost("{clientId}/reinstate")]
    [EnableRateLimiting("registration")]
    [HasPermission(PermissionType.OrganizationClientsManage)]
    [ProducesResponseType(typeof(OrganizationClientResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<ActionResult<OrganizationClientResponse>> Reinstate(Guid orgId, string clientId, CancellationToken ct)
    {
        return TransitionAsync(
            orgId,
            clientId,
            (organizationId, id, token) => clients.ReinstateAsync(organizationId, id, Actor(), token),
            ct);
    }
}
