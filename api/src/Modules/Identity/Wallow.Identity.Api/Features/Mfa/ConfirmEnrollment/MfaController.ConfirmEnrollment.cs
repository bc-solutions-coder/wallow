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
    /// Confirm TOTP enrollment and return backup codes.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user or a valid MFA partial-auth browser cookie. Accepts the enrollment Secret and a
    /// current authenticator Code, enables account MFA, and replaces backup codes with ten new codes. Returns the
    /// plaintext backup codes for storage by the user. A partial-auth enrollment also establishes the full browser
    /// sign-in cookie.
    /// </remarks>
    [HttpPost("enroll/confirm")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(MfaEnrollmentConfirmedResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmEnrollment([FromBody] MfaConfirmRequest request, CancellationToken ct)
    {
        string? userId = await ResolveEnrollmentUserIdAsync(ct);
        if (userId is null)
        {
            return this.Problem(IdentityErrors.MfaSessionMissing);
        }

        bool isValid = await mfaService.ValidateTotpAsync(request.Secret, request.Code, ct);
        if (!isValid)
        {
            return this.Problem(IdentityErrors.MfaCodeInvalid);
        }

        WallowUser? user = await userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return this.Problem(IdentityErrors.UserNotFound);
        }

        user.EnableMfa("totp", request.Secret);

        List<string> backupCodes = await mfaService.GenerateBackupCodesAsync(ct);
        string backupCodesHash = mfaService.SerializeBackupCodesForStorage(backupCodes);
        user.SetBackupCodes(backupCodesHash);

        IdentityResult result = await userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            return this.Problem(IdentityErrors.MfaUpdateFailed);
        }

        await messageBus.PublishAsync(new UserMfaEnabledEvent
        {
            UserId = Guid.Parse(userId)
        });

        // Complete sign-in for an enrollment flow carrying a partial-auth cookie.
        MfaPartialAuthPayload? partial = await mfaPartialAuthService.ValidatePartialCookieAsync(ct);
        if (partial is not null)
        {
            await mfaPartialAuthService.UpgradeToFullAuthAsync(userId, partial.RememberMe, ct);
        }

        return Ok(new { succeeded = true, backupCodes });
    }
}
