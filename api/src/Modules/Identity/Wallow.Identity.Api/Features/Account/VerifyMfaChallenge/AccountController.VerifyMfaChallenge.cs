using System.Text.Json;
using Asp.Versioning;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.DTOs;
using Wallow.Identity.Application.Helpers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Results;
using Wolverine;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class AccountController
{
    /// <summary>
    /// Complete a pending MFA sign-in challenge.
    /// </summary>
    /// <remarks>
    /// Requires the five-minute MFA partial-auth cookie from the browser sign-in flow. Accepts a current TOTP code or
    /// a backup code, which is consumed on success. Success replaces partial authentication with a full sign-in
    /// cookie and returns a signInTicket; repeated invalid codes can lock MFA verification.
    /// </remarks>
    [HttpPost("mfa/verify")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(MfaChallengeResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifyMfaChallenge([FromBody] Contracts.Requests.MfaVerifyRequest request, CancellationToken ct)
    {
        string? mfaIpAddress = HttpContext.Connection.RemoteIpAddress?.ToString();

        MfaPartialAuthPayload? payload = await mfaPartialAuthService.ValidatePartialCookieAsync(ct);
        if (payload is null)
        {
            return this.Problem(IdentityErrors.MfaSessionMissing);
        }

        WallowUser? user = await signInManager.UserManager.FindByIdAsync(payload.UserId);
        if (user is null || string.IsNullOrEmpty(user.TotpSecretEncrypted))
        {
            return this.Problem(IdentityErrors.MfaCodeInvalid);
        }

        if (user.IsMfaLockedOut(timeProvider))
        {
            await messageBus.PublishAsync(new UserMfaLockedOutEvent
            {
                UserId = user.Id,
                LockoutCount = user.MfaLockoutCount
            });
            return this.Problem(IdentityErrors.MfaLockedOut);
        }

        bool isValid = await mfaService.ValidateTotpAsync(user.TotpSecretEncrypted, request.Code, ct)
                       || await mfaService.ValidateBackupCodeAsync(payload.UserId, request.Code, ct);

        if (!isValid)
        {
            MfaLockoutResult lockoutResult = await mfaLockoutService.RecordFailureAsync(user.Id, 5, ct);
            if (lockoutResult.IsLockedOut)
            {
                await messageBus.PublishAsync(new UserMfaLockedOutEvent
                {
                    UserId = user.Id,
                    LockoutCount = lockoutResult.LockoutCount
                });
                return this.Problem(IdentityErrors.MfaLockedOut);
            }

            await messageBus.PublishAsync(new UserLoginFailedEvent
            {
                UserId = user.Id,
                IpAddress = mfaIpAddress,
                Reason = "invalid_mfa_code"
            });
            return this.Problem(IdentityErrors.MfaCodeInvalid);
        }

        await mfaLockoutService.ResetAsync(user.Id, ct);
        await mfaPartialAuthService.UpgradeToFullAuthAsync(payload.UserId, payload.RememberMe, ct);

        await messageBus.PublishAsync(new UserLoginSucceededEvent
        {
            UserId = user.Id,
            IpAddress = mfaIpAddress
        });

        string? email = user.Email;
        string? signInTicket = email is not null ? CreateSignInTicket(email, payload.RememberMe) : null;
        return Ok(new { succeeded = true, signInTicket });
    }
}
