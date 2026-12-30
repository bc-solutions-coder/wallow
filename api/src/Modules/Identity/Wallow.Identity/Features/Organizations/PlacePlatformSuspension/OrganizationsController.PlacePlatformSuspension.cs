using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Shared.Kernel.Extensions;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// Suspend an organization at platform level.
    /// </summary>
    /// <remarks>
    /// Requires a global administrator. Records the supplied reason and revokes organization access. Non-global
    /// administrators cannot mutate the organization while the platform suspension remains in effect.
    /// </remarks>
    [HttpPost("{id:guid}/platform-suspension")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult> PlacePlatformSuspension(
        Guid id, PlatformSuspensionRequest request, CancellationToken ct)
    {
        if (!User.IsGlobalAdmin())
        {
            return Forbid();
        }

        await orgService.SuspendByPlatformAsync(id, request.Reason, ActorId(), ct);
        return NoContent();
    }
}
