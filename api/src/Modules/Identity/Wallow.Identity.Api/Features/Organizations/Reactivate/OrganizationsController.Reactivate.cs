using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// Reactivate an archived organization.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsUpdate. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Restores the organization to
    /// active status. Revoked credentials and separate client suspensions are not restored.
    /// </remarks>
    [HttpPost("{id:guid}/reactivate")]
    [HasPermission(PermissionType.OrganizationsUpdate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Reactivate(Guid id, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsUpdate, ct))
        {
            return NotFound();
        }

        Guid actorId = Guid.Parse(User.GetUserId()!);
        await orgService.ReactivateAsync(id, actorId, ct);
        return NoContent();
    }
}
