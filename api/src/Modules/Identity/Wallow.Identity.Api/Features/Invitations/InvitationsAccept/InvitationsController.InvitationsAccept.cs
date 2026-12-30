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
    /// Accept an organization invitation.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user whose verified email matches the invitation, without an existing organization
    /// context. A valid pending invitation creates or approves membership using the invited organization default
    /// role. Expired invitations and suspended or denied memberships are rejected.
    /// </remarks>
    [HttpPost("{token}/accept")]
    [Authorize]
    [AllowWithoutOrganization]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult> Accept(string token, CancellationToken ct)
    {
        Guid userId = Guid.Parse(User.GetUserId()!);
        await invitationService.AcceptInvitationAsync(token, userId, ct);
        return NoContent();
    }
}
