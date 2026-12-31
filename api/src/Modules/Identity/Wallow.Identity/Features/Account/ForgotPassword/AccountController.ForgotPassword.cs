using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class AccountController
{
    /// <summary>
    /// Request a password-reset email.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Requests a reset email only for an existing account with a confirmed email
    /// address. Unknown and unconfirmed addresses receive the same succeeded=true response.
    /// </remarks>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AccountOperationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> ForgotPassword([FromBody] AccountForgotPasswordRequest request)
    {
        // Unknown and unconfirmed emails receive the same success response.
        WallowUser? user = await signInManager.UserManager.FindByEmailAsync(request.Email);
        if (user is not null && await signInManager.UserManager.IsEmailConfirmedAsync(user))
        {
            string token = await signInManager.UserManager.GeneratePasswordResetTokenAsync(user);
            string authUrl = GetRequiredAuthUrl();
            string resetUrl = $"{authUrl}/reset-password?token={Uri.EscapeDataString(token)}&email={Uri.EscapeDataString(user.Email!)}";

            LogPasswordResetRequested(user.Email!);

            await messageBus.PublishAsync(await mail.PrepareAsync(new PasswordResetRequestedEvent
            {
                UserId = user.Id,
                Email = user.Email!,
                ResetToken = token,
                ResetUrl = resetUrl
            }, user, token));
        }

        return Ok(new { succeeded = true });
    }
}
