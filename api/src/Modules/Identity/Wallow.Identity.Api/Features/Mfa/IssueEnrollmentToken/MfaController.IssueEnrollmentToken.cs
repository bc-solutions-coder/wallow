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
    /// Issue a token for browser MFA enrollment.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user with an email claim. Returns a protected enrollment token valid for 60 seconds.
    /// The authentication app exchanges this token for an MFA partial-auth cookie to continue enrollment.
    /// </remarks>
    [HttpPost("enroll/issue-token")]
    [ProducesResponseType(typeof(MfaEnrollmentTokenResponse), StatusCodes.Status200OK)]
    public IActionResult IssueEnrollmentToken()
    {
        string userId = GetUserIdClaim();
        string? email = User.GetEmail();

        if (string.IsNullOrEmpty(email))
        {
            return this.Problem(IdentityErrors.AuthEmailClaimMissing);
        }

        string token = CreateEnrollmentToken(userId, email);
        LogEnrollmentTokenIssued(userId);
        return Ok(new { token });
    }
}
