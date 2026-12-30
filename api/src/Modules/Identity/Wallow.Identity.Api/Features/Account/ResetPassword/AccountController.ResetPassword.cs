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
    /// Reset a password using an emailed token.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Uses the email and reset token from the recovery link to set NewPassword,
    /// subject to the password policy. Returns succeeded=true and publishes the password-change notification; an
    /// unknown account or invalid token returns a token problem.
    /// </remarks>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AccountOperationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ResetPassword([FromBody] AccountResetPasswordRequest request)
    {
        WallowUser? user = await signInManager.UserManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return this.Problem(IdentityErrors.AuthTokenInvalid);
        }

        // Keep password-policy failures distinct from invalid reset links.
        IdentityResult result = await signInManager.UserManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded)
        {
            IdentityError failure = result.Errors.First();
            return failure.Code == "InvalidToken"
                ? this.Problem(IdentityErrors.AuthTokenInvalid)
                : IdentityValidationProblem(failure);
        }

        await messageBus.PublishAsync(new PasswordChangedEvent
        {
            UserId = user.Id,
            Email = user.Email!,
            FirstName = user.FirstName
        });

        return Ok(new { succeeded = true });
    }
}
