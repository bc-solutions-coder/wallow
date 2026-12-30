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
    /// Confirm an account email address.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Accepts the email and confirmation token from the verification link. Success
    /// confirms the address and publishes the email-verification event without signing the user in.
    /// </remarks>
    /// <param name="email">Email address from the verification link.</param>
    /// <param name="token">Email-confirmation token from the verification link.</param>
    [HttpGet("verify-email")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AccountOperationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> VerifyEmail([FromQuery] string email, [FromQuery] string token)
    {
        WallowUser? user = await signInManager.UserManager.FindByEmailAsync(email);
        if (user is null)
        {
            return this.Problem(IdentityErrors.AuthTokenInvalid);
        }

        IdentityResult result = await signInManager.UserManager.ConfirmEmailAsync(user, token);
        if (!result.Succeeded)
        {
            return this.Problem(IdentityErrors.AuthTokenInvalid);
        }

        await messageBus.PublishAsync(new EmailVerifiedEvent
        {
            UserId = user.Id,
            Email = user.Email!,
            FirstName = user.FirstName,
            LastName = user.LastName
        });

        return Ok(new { succeeded = true });
    }
}
