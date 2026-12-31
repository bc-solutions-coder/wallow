using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class AccountController
{
    /// <summary>
    /// Verify a passwordless sign-in link.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Consumes the currently valid emailed token exactly once.
    /// Returns the email and a signInTicket valid for 60 seconds for browser navigation to exchange-ticket; it does
    /// not return an access token.
    /// </remarks>
    /// <param name="token">Complete token from the emailed magic link.</param>
    /// <param name="rememberMe">Whether the eventual browser sign-in cookie persists across browser sessions.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpGet("passwordless/magic-link/verify")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PasswordlessVerificationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifyMagicLink([FromQuery] string token, [FromQuery] bool rememberMe = false, CancellationToken ct = default)
    {
        Result<IdentityMailClaim> result = await passwordlessService.ValidateMagicLinkAsync(token, ct);
        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        IdentityMailClaim claim = result.Value;
        string email = claim.Email;
        string signInTicket = CreateSignInTicket(claim.UserId, email, claim.SecurityStamp, rememberMe);
        return Ok(new { succeeded = true, email, signInTicket });
    }
}
