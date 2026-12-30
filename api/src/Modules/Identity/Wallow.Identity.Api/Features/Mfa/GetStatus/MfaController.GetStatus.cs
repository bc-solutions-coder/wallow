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
    /// Get the current user MFA status.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user. Returns whether MFA is enabled, the configured method, and the number of
    /// remaining backup codes. MFA belongs to the account across organizations.
    /// </remarks>
    [HttpGet("status")]
    [ProducesResponseType(typeof(MfaStatusResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStatus()
    {
        string userId = GetUserIdClaim();

        WallowUser? user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return this.Problem(IdentityErrors.UserNotFound);
        }

        int backupCodeCount = 0;
        if (!string.IsNullOrEmpty(user.BackupCodesHash))
        {
            try
            {
                List<string>? hashes = JsonSerializer.Deserialize<List<string>>(user.BackupCodesHash);
                backupCodeCount = hashes?.Count ?? 0;
            }
            catch (JsonException) { }
        }

        return Ok(new { enabled = user.MfaEnabled, method = user.MfaMethod, backupCodeCount });
    }
}
