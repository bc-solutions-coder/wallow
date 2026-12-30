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
    /// Verify a passwordless sign-in link.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Validates the emailed token and removes it after successful validation.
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
        Result<string> result = await passwordlessService.ValidateMagicLinkAsync(token, ct);
        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        string email = result.Value;
        string signInTicket = CreateSignInTicket(email, rememberMe);
        return Ok(new { succeeded = true, email, signInTicket });
    }
}
