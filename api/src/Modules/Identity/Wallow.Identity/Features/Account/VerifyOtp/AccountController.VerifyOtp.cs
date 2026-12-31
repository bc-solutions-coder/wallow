using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class AccountController
{
    /// <summary>
    /// Verify an email sign-in code.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Accepts the email and current six-digit code, then consumes the code on
    /// success. Returns the email and a signInTicket valid for 60 seconds for browser navigation to exchange-ticket;
    /// RememberMe controls the eventual cookie persistence.
    /// </remarks>
    [HttpPost("passwordless/otp/verify")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PasswordlessVerificationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpRequest request, CancellationToken ct)
    {
        Result<string> result = await passwordlessService.ValidateOtpAsync(request.Email, request.Code, ct);
        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        string email = result.Value;
        string signInTicket = CreateSignInTicket(email, request.RememberMe);
        return Ok(new { succeeded = true, email, signInTicket });
    }
}
