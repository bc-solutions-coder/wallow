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
    /// Disable MFA for a specified account.
    /// </summary>
    /// <remarks>
    /// Requires authentication. Targets the account by userId and clears its MFA configuration and backup codes
    /// without asking for its password. Returns succeeded=true, or a user-not-found problem if the account does not
    /// exist.
    /// </remarks>
    /// <param name="userId">Account user identifier whose MFA configuration is cleared.</param>
    /// <param name="_">Unused cancellation token.</param>
    [HttpPost("admin/{userId}/disable")]
    [ProducesResponseType(typeof(MfaOperationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> AdminDisableMfa(string userId, CancellationToken _)
    {
        WallowUser? user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return this.Problem(IdentityErrors.UserNotFound);
        }

        user.DisableMfa();
        await userManager.UpdateAsync(user);

        return Ok(new { succeeded = true });
    }
}
