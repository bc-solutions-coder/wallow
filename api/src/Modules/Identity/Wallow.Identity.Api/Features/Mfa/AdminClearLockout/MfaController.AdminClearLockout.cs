using System.Security.Cryptography;
using System.Text.Json;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Extensions;
using Wolverine;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class MfaController
{
    /// <summary>
    /// Clear password and MFA lockout for an account.
    /// </summary>
    /// <remarks>
    /// Requires authentication. Clears the target account password lockout, failed-password count, and MFA lockout
    /// state. Returns succeeded=true and records the current user as the actor in the lockout-cleared event.
    /// </remarks>
    /// <param name="userId">Account user identifier whose lockout state is cleared.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpPost("admin/{userId}/clear-lockout")]
    [ProducesResponseType(typeof(MfaOperationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> AdminClearLockout(string userId, CancellationToken ct)
    {
        WallowUser? user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return this.Problem(IdentityErrors.UserNotFound);
        }

        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);
        await mfaLockoutService.ResetAsync(user.Id, ct);

        string currentUserId = GetUserIdClaim();
        await messageBus.PublishAsync(new UserMfaLockoutClearedEvent
        {
            UserId = user.Id,
            ClearedByUserId = Guid.Parse(currentUserId)
        });

        return Ok(new { succeeded = true });
    }
}
