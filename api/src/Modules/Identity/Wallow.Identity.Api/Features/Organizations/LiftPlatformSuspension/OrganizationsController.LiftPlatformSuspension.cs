using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Kernel.Extensions;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// Lift an organization platform suspension.
    /// </summary>
    /// <remarks>
    /// Requires a global administrator. Clears the addressed organization platform suspension. Revoked tokens,
    /// archive status, and separate client suspensions remain unchanged.
    /// </remarks>
    [HttpDelete("{id:guid}/platform-suspension")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult> LiftPlatformSuspension(Guid id, CancellationToken ct)
    {
        if (!User.IsGlobalAdmin())
        {
            return Forbid();
        }

        await orgService.ReinstateByPlatformAsync(id, ActorId(), ct);
        return NoContent();
    }
}
