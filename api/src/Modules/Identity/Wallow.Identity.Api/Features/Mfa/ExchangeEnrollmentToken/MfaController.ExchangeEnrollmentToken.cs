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
    /// Exchange an enrollment token for an MFA cookie.
    /// </summary>
    /// <remarks>
    /// Available without authentication and intended for the browser enrollment flow. Accepts an unexpired token from
    /// enroll/issue-token and sets a five-minute MFA partial-auth cookie. Returns succeeded=true so the browser can
    /// continue with TOTP enrollment.
    /// </remarks>
    /// <param name="token">Enrollment token returned by enroll/issue-token within the last 60 seconds.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpPost("enroll/exchange-token")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(MfaOperationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ExchangeEnrollmentToken([FromQuery] string token, CancellationToken ct)
    {
        EnrollmentTokenPayload? payload = ValidateEnrollmentToken(token);
        if (payload is null)
        {
            return this.Problem(IdentityErrors.MfaEnrollmentTokenInvalid);
        }

        await mfaPartialAuthService.IssuePartialCookieAsync(
            new MfaPartialAuthPayload(payload.UserId, payload.Email, "web_settings", false, DateTimeOffset.UtcNow),
            ct);

        return Ok(new { succeeded = true });
    }
}
