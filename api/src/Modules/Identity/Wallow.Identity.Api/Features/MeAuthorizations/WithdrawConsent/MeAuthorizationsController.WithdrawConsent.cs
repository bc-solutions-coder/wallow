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
    /// Withdraw consent for an application.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user, without an organization context or management permission. Uses an
    /// authorization ID from your consent list to request revocation of that consent and your tokens for its
    /// application. A missing, invalid, or other user consent returns 404.
    /// </remarks>
    [HttpDelete("{authorizationId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> WithdrawConsent(string authorizationId, CancellationToken ct)
    {
        Guid userId = Guid.Parse(User.GetUserId()!);
        bool withdrawn = await connectedApplications.WithdrawAsync(userId, authorizationId, ct);
        return withdrawn ? NoContent() : NotFound();
    }
}
