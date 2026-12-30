using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Kernel.Extensions;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class SessionController
{
    /// <summary>
    /// Revoke one of the current user sign-in sessions.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user. Marks the owned session revoked and revokes credentials associated with its
    /// OIDC session identifier. Returns no content after revocation; the session must belong to the caller.
    /// </remarks>
    /// <param name="sessionId">Session ID returned by the session list, not an access token.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpDelete("{sessionId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RevokeSession(Guid sessionId, CancellationToken ct)
    {
        Guid userId = Guid.Parse(User.GetUserId()!);
        await sessionService.RevokeSessionAsync(sessionId, userId, ct);
        return NoContent();
    }
}
