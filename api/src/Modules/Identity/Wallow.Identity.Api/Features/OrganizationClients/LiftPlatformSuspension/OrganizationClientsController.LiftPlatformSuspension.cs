using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Wallow.Identity.Api.Authorization;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Helpers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Enums;
using Wallow.Shared.Kernel.Configuration;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationClientsController
{
    /// <summary>
    /// Lift a client platform suspension.
    /// </summary>
    /// <remarks>
    /// Requires a global administrator and a client owned by the addressed organization. Clears the platform
    /// suspension and returns the updated client. Revoked tokens and other client or organization restrictions remain
    /// unchanged.
    /// </remarks>
    [HttpDelete("{clientId}/platform-suspension")]
    [EnableRateLimiting("registration")]
    [ProducesResponseType(typeof(OrganizationClientResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<OrganizationClientResponse>> LiftPlatformSuspension(
        Guid orgId,
        string clientId,
        CancellationToken ct)
    {
        if (!User.IsGlobalAdmin())
        {
            return Forbid();
        }

        return await TransitionAsync(
            orgId,
            clientId,
            (organizationId, id, token) => clients.ReinstateByPlatformAsync(organizationId, id, Actor(), token),
            ct);
    }
}
