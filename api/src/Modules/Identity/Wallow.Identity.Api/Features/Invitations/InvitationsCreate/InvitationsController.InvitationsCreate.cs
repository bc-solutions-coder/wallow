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
    /// Invite a user to the resolved organization.
    /// </summary>
    /// <remarks>
    /// Requires OrganizationsManageMembers in the resolved tenant. Creates an email invitation valid for seven days,
    /// or renews an outstanding invitation with the same token, and requests delivery. Existing active members cannot
    /// be invited; the response includes invitation status and expiry.
    /// </remarks>
    [HttpPost]
    [Authorize]
    [HasPermission(PermissionType.OrganizationsManageMembers)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    public async Task<ActionResult<InvitationResponse>> Create(
        CreateInvitationRequest request, CancellationToken ct)
    {
        Guid userId = Guid.Parse(User.GetUserId()!);

        Invitation invitation = await invitationService.CreateInvitationAsync(request.Email, userId, ct);

        InvitationResponse response = MapToResponse(invitation);
        return CreatedAtAction(nameof(Verify), new { token = invitation.Token }, response);
    }
}
