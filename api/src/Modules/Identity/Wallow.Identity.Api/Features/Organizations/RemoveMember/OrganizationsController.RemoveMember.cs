using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// Remove an organization member.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Deletes the membership and
    /// revokes its access. Removing the last active owner is rejected.
    /// </remarks>
    [HttpDelete("{id:guid}/members/{userId:guid}")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RemoveMember(Guid id, Guid userId, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        await orgService.RemoveMemberAsync(id, userId, ActorId(), ct);
        return NoContent();
    }
}
