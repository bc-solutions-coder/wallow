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
    /// Look up an invitation token.
    /// </summary>
    /// <remarks>
    /// Allows anonymous access without an organization context. Returns the matching invitation recipient, status,
    /// and expiry, including invitations that are no longer pending. A successful lookup does not guarantee that
    /// acceptance is allowed; unknown tokens return 404.
    /// </remarks>
    [HttpGet("verify/{token}")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<InvitationResponse>> Verify(string token, CancellationToken ct)
    {
        Invitation? invitation = await invitationService.GetInvitationByTokenAsync(token, ct);
        if (invitation is null)
        {
            return this.Problem(IdentityErrors.InvitationNotFound);
        }

        return Ok(MapToResponse(invitation));
    }
}
