using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using StackExchange.Redis;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class AccountController
{
    /// <summary>
    /// Register an account and request email verification.
    /// </summary>
    /// <remarks>
    /// Available without authentication and does not sign the user in or grant organization membership.
    /// LoginMethod=passwordless creates an account without a password; other values require matching password fields
    /// and the password policy. A supplied clientId must identify an existing client, and an allowed returnUrl is
    /// carried into the verification link. Returns succeeded=true after requesting the verification email.
    /// </remarks>
    [HttpPost("register")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AccountOperationResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Register([FromBody] AccountRegisterRequest request)
    {
        bool isPasswordless = string.Equals(request.LoginMethod, "passwordless", StringComparison.OrdinalIgnoreCase);

        if (!isPasswordless && request.Password != request.ConfirmPassword)
        {
            return this.Problem(IdentityErrors.AuthPasswordsDoNotMatch);
        }

        // Supplied client ids must resolve to an organization.
        if (!string.IsNullOrEmpty(request.ClientId)
            && await clientTenantResolver.ResolveAsync(request.ClientId) is null)
        {
            return this.Problem(IdentityErrors.AuthClientIdInvalid);
        }

        // Names are placeholders until the user edits their profile.
        WallowUser user = WallowUser.Create(
            firstName: "New",
            lastName: "User",
            email: request.Email,
            timeProvider: timeProvider);

        IdentityResult result;
        if (isPasswordless)
        {
            user.SetPasswordless();
            result = await signInManager.UserManager.CreateAsync(user);
        }
        else
        {
            result = await signInManager.UserManager.CreateAsync(user, request.Password);
        }

        if (!result.Succeeded)
        {
            IdentityError failure = result.Errors.First();
            if (failure.Code is not ("DuplicateEmail" or "DuplicateUserName"))
            {
                return IdentityValidationProblem(failure);
            }

            // A previously issued link may have expired or predate operation tracking.
            // Recover the existing account without mutating it, authenticating, or
            // trusting redirect parameters from a second anonymous registration.
            WallowUser? existing = await signInManager.UserManager.FindByEmailAsync(request.Email);
            if (existing is not { IsActive: true, EmailConfirmed: false, Email: not null } ||
                await signInManager.UserManager.IsLockedOutAsync(existing) ||
                !await redis.GetDatabase().StringSetAsync($"identity:mail:reissue:{existing.Id:N}",
                    "1", TimeSpan.FromMinutes(1), keepTtl: false, when: When.NotExists))
            {
                return this.Problem(IdentityErrors.AuthEmailTaken);
            }

            bool hasPassword = await signInManager.UserManager.HasPasswordAsync(existing);
            if (hasPassword == isPasswordless ||
                (hasPassword && !await signInManager.UserManager.CheckPasswordAsync(existing, request.Password)))
            {
                return this.Problem(IdentityErrors.AuthEmailTaken);
            }

            user = existing;
            request = request with { ReturnUrl = null };
        }

        // Enrollment during authorization decides membership; anonymous registration grants none.

        string token = await signInManager.UserManager.GenerateEmailConfirmationTokenAsync(user);
        string authUrl = GetRequiredAuthUrl();
        string verifyUrl = $"{authUrl}/verify-email/confirm?token={Uri.EscapeDataString(token)}&email={Uri.EscapeDataString(user.Email!)}";

        // Preserve local invitation routes as well as allowed absolute return URLs.
        if (!string.IsNullOrEmpty(request.ReturnUrl)
            && (Url.IsLocalUrl(request.ReturnUrl)
                || await redirectUriValidator.IsAllowedAsync(request.ReturnUrl, request.ClientId)))
        {
            verifyUrl += $"&returnUrl={Uri.EscapeDataString(request.ReturnUrl)}";
        }

        LogEmailVerificationRequested(user.Email!);

        await messageBus.PublishAsync(await mail.PrepareAsync(new EmailVerificationRequestedEvent
        {
            UserId = user.Id,
            Email = user.Email!,
            FirstName = user.FirstName,
            VerifyUrl = verifyUrl
        }, user, token));

        return Ok(new { succeeded = true });
    }
}
