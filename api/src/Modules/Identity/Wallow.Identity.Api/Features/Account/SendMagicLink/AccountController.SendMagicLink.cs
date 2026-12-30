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
    /// Request a passwordless sign-in link.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Requests an email for an existing account and carries ReturnUrl and ClientId
    /// into the link flow. Unknown addresses receive the same succeeded=true response. Magic-link and OTP sends share
    /// a per-address rate limit.
    /// </remarks>
    [HttpPost("passwordless/magic-link")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AccountOperationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> SendMagicLink([FromBody] SendMagicLinkRequest request, CancellationToken ct)
    {
        Result result = await passwordlessService.SendMagicLinkAsync(request.Email, ct, request.ReturnUrl, request.ClientId);
        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        // A successful dispatch result does not disclose whether the email exists.
        return Ok(new { succeeded = true });
    }
}
