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
            return failure.Code switch
            {
                "DuplicateEmail" or "DuplicateUserName" => this.Problem(IdentityErrors.AuthEmailTaken),
                _ => IdentityValidationProblem(failure)
            };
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

        await messageBus.PublishAsync(new EmailVerificationRequestedEvent
        {
            UserId = user.Id,
            Email = user.Email!,
            FirstName = user.FirstName,
            VerifyUrl = verifyUrl
        });

        return Ok(new { succeeded = true });
    }
}
