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
    /// Disable MFA for the current user.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user and their current password. Disables account MFA and clears its secret and
    /// backup codes. Returns a problem when the password is invalid or MFA is already disabled.
    /// </remarks>
    [HttpPost("disable")]
    [ProducesResponseType(typeof(MfaOperationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Disable([FromBody] MfaDisableRequest request, CancellationToken _)
    {
        string currentUserId = GetUserIdClaim();

        WallowUser? user = await userManager.FindByIdAsync(currentUserId);
        if (user is null)
        {
            return this.Problem(IdentityErrors.UserNotFound);
        }

        bool passwordValid = await userManager.CheckPasswordAsync(user, request.Password);
        if (!passwordValid)
        {
            return this.Problem(IdentityErrors.MfaPasswordInvalid);
        }

        if (!user.MfaEnabled)
        {
            return this.Problem(IdentityErrors.MfaNotEnabled);
        }

        user.DisableMfa();
        await userManager.UpdateAsync(user);

        await messageBus.PublishAsync(new UserMfaDisabledEvent
        {
            UserId = Guid.Parse(currentUserId)
        });

        return Ok(new { succeeded = true });
    }
}
