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
    /// Replace the current user MFA backup codes.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user and their current password. Replaces all stored backup codes with ten new codes
    /// and returns their plaintext values. Previously issued backup codes stop working.
    /// </remarks>
    [HttpPost("backup-codes/regenerate")]
    [ProducesResponseType(typeof(MfaBackupCodesResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> RegenerateBackupCodes([FromBody] MfaRegenerateBackupCodesRequest request, CancellationToken ct)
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

        List<string> codes = await mfaService.GenerateBackupCodesAsync(ct);
        string backupCodesHash = mfaService.SerializeBackupCodesForStorage(codes);
        user.SetBackupCodes(backupCodesHash);
        await userManager.UpdateAsync(user);

        await messageBus.PublishAsync(new UserMfaBackupCodesRegeneratedEvent
        {
            UserId = Guid.Parse(currentUserId)
        });

        return Ok(new { codes });
    }
}
