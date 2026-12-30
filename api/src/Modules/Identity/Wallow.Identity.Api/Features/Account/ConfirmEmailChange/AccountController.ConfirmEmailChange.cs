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
    /// Confirm a requested email change.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Uses the userId, newEmail, and token from the confirmation link to update
    /// both email and username. Clears the pending change and publishes the email-change event on success; expired
    /// pending requests or invalid tokens return problems.
    /// </remarks>
    /// <param name="token">Email-change confirmation token from the emailed link.</param>
    /// <param name="userId">User identifier from the confirmation link.</param>
    /// <param name="newEmail">New email address bound to the confirmation token.</param>
    [HttpGet("confirm-email-change")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AccountOperationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ConfirmEmailChange(
        [FromQuery] string token,
        [FromQuery] string userId,
        [FromQuery] string newEmail)
    {
        WallowUser? user = await signInManager.UserManager.FindByIdAsync(userId);
        if (user is null)
        {
            return this.Problem(IdentityErrors.AuthTokenInvalid);
        }

        if (user.PendingEmailExpiry < timeProvider.GetUtcNow())
        {
            user.ClearPendingEmailChange();
            await signInManager.UserManager.UpdateAsync(user);
            return this.Problem(IdentityErrors.AuthTokenExpired);
        }

        string oldEmail = user.Email!;

        IdentityResult result = await signInManager.UserManager.ChangeEmailAsync(user, newEmail, token);
        if (!result.Succeeded)
        {
            return this.Problem(IdentityErrors.AuthTokenInvalid);
        }

        await signInManager.UserManager.SetUserNameAsync(user, newEmail);
        user.ClearPendingEmailChange();
        await signInManager.UserManager.UpdateAsync(user);

        await messageBus.PublishAsync(new UserEmailChangedEvent
        {
            UserId = user.Id,
            OldEmail = oldEmail,
            NewEmail = newEmail
        });

        return Ok(new { succeeded = true });
    }
}
