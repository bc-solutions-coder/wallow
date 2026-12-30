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
    /// Check whether a redirect origin is allowed.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Checks the absolute URI origin against registered sign-in and post-logout
    /// origins plus the authentication app origin. A clientId limits registered origins to that client; omission
    /// checks all clients. Returns allowed=false for missing or invalid URIs; this does not validate an exact OIDC
    /// redirect URI.
    /// </remarks>
    /// <param name="uri">Absolute URI whose origin is checked.</param>
    /// <param name="clientId">Optional OIDC client identifier that limits the registered origins.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpGet("redirect-uri/validate")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(RedirectUriValidationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ValidateRedirectUri(
        [FromQuery] string? uri,
        [FromQuery] string? clientId,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(uri))
        {
            return Ok(new { allowed = false });
        }

        bool result = await redirectUriValidator.IsAllowedAsync(uri, clientId, ct);
        return Ok(new { allowed = result });
    }
}
