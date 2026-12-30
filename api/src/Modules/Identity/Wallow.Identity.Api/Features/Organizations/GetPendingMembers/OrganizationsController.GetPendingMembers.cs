using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Identity.Api.Authorization;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Api.Controllers;

public partial class OrganizationsController
{
    /// <summary>
    /// List pending membership requests.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers. The organization must be the resolved tenant, or you must be a global
    /// administrator or hold this permission through membership in that organization. Returns requester profiles and
    /// request times, oldest first.
    /// </remarks>
    [HttpGet("{id:guid}/members/pending")]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<PendingMembershipDto>>> GetPendingMembers(
        Guid id, CancellationToken ct)
    {
        if (!await CanAddressOrganizationAsync(id, PermissionType.OrganizationsManageMembers, ct))
        {
            return NotFound();
        }

        return Ok(await membershipReview.GetPendingAsync(id, ct));
    }
}
