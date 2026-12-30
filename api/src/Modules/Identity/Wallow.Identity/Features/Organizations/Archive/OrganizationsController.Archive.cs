using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// Archive an organization.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsUpdate. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Archives the organization and
    /// revokes organization access. Registration and membership records remain available for reactivation.
    /// </remarks>
    [HttpPost("{id:guid}/archive")]
    [HasPermission(PermissionType.OrganizationsUpdate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Archive(Guid id, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsUpdate, ct))
        {
            return NotFound();
        }

        Guid actorId = Guid.Parse(User.GetUserId()!);
        await orgService.ArchiveAsync(id, actorId, ct);
        return NoContent();
    }
}
