using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.DTOs;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// List denied membership requests.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Returns denied memberships with
    /// requester profiles, ordered by most recent review.
    /// </remarks>
    [HttpGet("{id:guid}/members/denied")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ReviewedMembershipDto>>> GetDeniedMembers(
        Guid id, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        return Ok(await membershipReview.GetDeniedAsync(id, ct));
    }
}
