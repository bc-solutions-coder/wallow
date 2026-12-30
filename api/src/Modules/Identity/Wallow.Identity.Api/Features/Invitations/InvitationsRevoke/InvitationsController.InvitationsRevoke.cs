using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Api.Controllers;

public partial class InvitationsController
{
    /// <summary>
    /// Revoke an organization invitation.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers in the resolved tenant. Revokes a pending invitation identified by its ID,
    /// preventing acceptance. An invitation outside the resolved tenant or a missing invitation returns 404.
    /// </remarks>
    [HttpDelete("{id:guid}")]
    [Authorize]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Revoke(Guid id, CancellationToken ct)
    {
        Guid userId = Guid.Parse(User.GetUserId()!);
        await invitationService.RevokeInvitationAsync(id, userId, ct);
        return NoContent();
    }
}
