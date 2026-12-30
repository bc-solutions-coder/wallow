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
    /// Verify an email sign-in code.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Accepts the email and six-digit code, then removes the stored code on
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
