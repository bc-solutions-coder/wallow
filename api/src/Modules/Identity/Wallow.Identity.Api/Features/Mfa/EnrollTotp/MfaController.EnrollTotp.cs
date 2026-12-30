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
    /// Generate a TOTP enrollment secret.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user or a valid MFA partial-auth browser cookie. Returns a base32 secret and an
    /// otpauth URI for an authenticator app. MFA is enabled only after enroll/confirm receives the secret and a valid
    /// code.
    /// </remarks>
    [HttpPost("enroll/totp")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(MfaEnrollmentSecretResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> EnrollTotp(CancellationToken ct)
    {
        string? userId = await ResolveEnrollmentUserIdAsync(ct);
        if (userId is null)
        {
            return this.Problem(IdentityErrors.MfaSessionMissing);
        }

        (string secret, string qrUri) = await mfaService.GenerateEnrollmentSecretAsync(userId, ct);

        return Ok(new { secret, qrUri });
    }
}
