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
    /// Request a change to the current user email.
    /// </summary>
    /// <remarks>
    /// Requires an authenticated user. Records a pending email change with a 24-hour expiry and requests a
    /// confirmation email to NewEmail. The current address remains in use until confirmation; unchanged addresses and
    /// requests exceeding the per-user rate limit return problems.
    /// </remarks>
    [HttpPost("change-email")]
    [Authorize]
    [ProducesResponseType(typeof(AccountOperationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ChangeEmail([FromBody] ChangeEmailRequest request)
    {
        string? userId = User.GetUserId();
        if (string.IsNullOrEmpty(userId))
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        WallowUser? user = await signInManager.UserManager.FindByIdAsync(userId);
        if (user is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        if (string.Equals(user.Email, request.NewEmail, StringComparison.OrdinalIgnoreCase))
        {
            return this.Problem(IdentityErrors.AuthEmailUnchanged);
        }

        Result throttle = await emailChangeRateLimiter.CheckAsync(userId);
        if (throttle.IsFailure)
        {
            return this.Problem(SharedErrors.RateLimitExceeded, retryAfter: throttle.Error.RetryAfter);
        }

        DateTimeOffset expiry = timeProvider.GetUtcNow().AddHours(24);
        user.InitiateEmailChange(request.NewEmail, expiry, timeProvider);
        await signInManager.UserManager.UpdateAsync(user);

        string token = await signInManager.UserManager.GenerateChangeEmailTokenAsync(user, request.NewEmail);
        string authUrl = GetRequiredAuthUrl();
        string confirmUrl = $"{authUrl}/confirm-email-change?token={Uri.EscapeDataString(token)}&userId={Uri.EscapeDataString(userId)}&newEmail={Uri.EscapeDataString(request.NewEmail)}";

        await messageBus.PublishAsync(new UserEmailChangeRequestedEvent
        {
            UserId = user.Id,
            NewEmail = request.NewEmail,
            ConfirmationUrl = confirmUrl,
            ExpiresAt = expiry
        });

        return Ok(new { succeeded = true });
    }
}
