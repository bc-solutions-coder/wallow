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
    /// List the current user active sign-in sessions.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user. Returns unrevoked, unexpired account sessions across organizations, ordered
    /// newest first, with creation, activity, and expiry timestamps.
    /// </remarks>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<SessionDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListSessions(CancellationToken ct)
    {
        Guid userId = Guid.Parse(User.GetUserId()!);
        List<ActiveSession> sessions = await sessionService.GetActiveSessionsAsync(userId, ct);
        List<SessionDto> dtos = sessions
            .Select(s => new SessionDto(s.Id.Value, s.CreatedAt, s.LastActivityAt, s.ExpiresAt))
            .ToList();
        return Ok(dtos);
    }
}
