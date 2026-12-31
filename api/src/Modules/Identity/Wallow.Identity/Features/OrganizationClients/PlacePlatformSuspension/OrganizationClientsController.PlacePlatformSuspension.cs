using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Shared.Kernel.Extensions;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationClientsController
{
    /// <summary>
    /// Suspend a client at platform level.
    /// </summary>
    /// <remarks>
    /// Requires a global administrator and a client owned by the addressed organization. Records the supplied reason,
    /// revokes client access, and returns the updated client. A missing client or organization ownership mismatch
    /// returns 404.
    /// </remarks>
    [HttpPost("{clientId}/platform-suspension")]
    [EnableRateLimiting("registration")]
    [ProducesResponseType(typeof(OrganizationClientResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<OrganizationClientResponse>> PlacePlatformSuspension(
        Guid orgId,
        string clientId,
        [FromBody] PlatformSuspensionRequest request,
        CancellationToken ct)
    {
        if (!User.IsGlobalAdmin())
        {
            return Forbid();
        }

        return await TransitionAsync(
            orgId,
            clientId,
            (organizationId, id, token) => clients.SuspendByPlatformAsync(
                organizationId, id, request.Reason, Actor(), token),
            ct);
    }
}
