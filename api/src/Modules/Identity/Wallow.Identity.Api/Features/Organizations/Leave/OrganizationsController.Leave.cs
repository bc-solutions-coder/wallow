using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// Leave an organization.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated member, without a management permission. Removes the caller membership and revokes
    /// access to that organization. Leaving as the last active owner is rejected, and platform suspension prevents
    /// this action for non-global administrators.
    /// </remarks>
    [HttpPost("{id:guid}/leave")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult> Leave(Guid id, CancellationToken ct)
    {
        await membershipReview.LeaveAsync(id, ActorId(), ct);
        return NoContent();
    }
}
