using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class MeAuthorizationsController
{
    /// <summary>
    /// List your application consents.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user, without an organization context or management permission. Returns valid
    /// permanent consent records for existing applications, newest first, including authorization IDs and granted
    /// scopes.
    /// </remarks>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ConnectedApplicationDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ConnectedApplicationDto>>> ListConnectedApplications(
        CancellationToken ct)
    {
        Guid userId = Guid.Parse(User.GetUserId()!);
        return Ok(await connectedApplications.GetConnectedApplicationsAsync(userId, ct));
    }
}
