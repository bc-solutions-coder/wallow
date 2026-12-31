using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationClientsController
{
    /// <summary>
    /// Suspend an organization client.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationClientsManage. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Revokes client access while
    /// retaining registration, branding, and permanent consents. Returns the updated client status.
    /// </remarks>
    [HttpPost("{clientId}/suspend")]
    [EnableRateLimiting("registration")]
    [HasPermission(PermissionType.OrganizationClientsManage)]
    [ProducesResponseType(typeof(OrganizationClientResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<ActionResult<OrganizationClientResponse>> Suspend(Guid orgId, string clientId, CancellationToken ct)
    {
        return TransitionAsync(
            orgId,
            clientId,
            (organizationId, id, token) => clients.SuspendAsync(organizationId, id, Actor(), token),
            ct);
    }
}
