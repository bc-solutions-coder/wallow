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
    /// Finish external registration after terms acceptance.
    /// </summary>
    /// <remarks>
    /// Requires the ExternalLoginState browser cookie from the external callback and acceptedTerms=true. Creates or
    /// links the account, signs in with a nonpersistent cookie, and clears the registration cookie. New accounts
    /// receive email verification when the provider email is unverified; the browser redirects to the validated
    /// return destination.
    /// </remarks>
    /// <param name="acceptedTerms">Whether the user accepted the terms.</param>
    /// <param name="returnUrl">Allowed absolute return destination; otherwise the authentication app is used.</param>
    /// <param name="clientId">Optional client identifier for redirect-origin validation.</param>
    [HttpGet("complete-external-registration")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status302Found)]
    public async Task<IActionResult> CompleteExternalRegistration(
        [FromQuery] bool acceptedTerms,
        [FromQuery] string returnUrl,
        [FromQuery] string? clientId = null)
    {
        string authUrl = GetRequiredAuthUrl();

        string validatedReturnUrl = authUrl;
        if (!string.IsNullOrEmpty(returnUrl) && await redirectUriValidator.IsAllowedAsync(returnUrl, clientId))
        {
            validatedReturnUrl = returnUrl;
        }

        if (!acceptedTerms)
        {
            return Redirect(
                $"{authUrl}/accept-terms?error=terms_required&returnUrl={Uri.EscapeDataString(validatedReturnUrl)}{BuildClientIdQuery(clientId)}");
        }

        string? cookieValue = Request.Cookies["ExternalLoginState"];
        if (string.IsNullOrEmpty(cookieValue))
        {
            return Redirect($"{authUrl}/login?error=session_expired");
        }

        ExternalLoginStatePayload? state;
        try
        {
            IDataProtector protector = dataProtectionProvider.CreateProtector("ExternalLogin");
            state = JsonSerializer.Deserialize<ExternalLoginStatePayload>(protector.Unprotect(cookieValue));
        }
        catch (Exception)
        {
            Response.Cookies.Delete("ExternalLoginState");
            return Redirect($"{authUrl}/login?error=session_expired");
        }

        if (state is null || string.IsNullOrEmpty(state.LoginProvider) ||
            string.IsNullOrEmpty(state.ProviderKey) || string.IsNullOrEmpty(state.Email) ||
            state.FirstName is null || state.LastName is null)
        {
            Response.Cookies.Delete("ExternalLoginState");
            return Redirect($"{authUrl}/login?error=session_expired");
        }

        string loginProvider = state.LoginProvider;
        string providerKey = state.ProviderKey;
        string email = state.Email;
        string firstName = state.FirstName;
        string lastName = state.LastName;
        bool emailVerified = state.EmailVerified;

        // The account may have been created while the terms page was open.
        WallowUser? existingUser = await signInManager.UserManager.FindByEmailAsync(email);
        if (existingUser is not null)
        {
            if (!emailVerified)
            {
                Response.Cookies.Delete("ExternalLoginState");
                return Redirect($"{authUrl}/login?error=external_login_failed");
            }

            IdentityResult existingUserLoginResult = await signInManager.UserManager.AddLoginAsync(
                existingUser, new UserLoginInfo(loginProvider, providerKey, loginProvider));
            if (!existingUserLoginResult.Succeeded)
            {
                LogExternalLoginFailed(loginProvider, "Failed to link external login to existing account");
                Response.Cookies.Delete("ExternalLoginState");
                return Redirect($"{authUrl}/login?error=external_login_failed");
            }

            await signInManager.SignInAsync(existingUser, isPersistent: false);
            Response.Cookies.Delete("ExternalLoginState");
            return Redirect(validatedReturnUrl);
        }

        WallowUser user = WallowUser.Create(
            firstName: firstName,
            lastName: lastName,
            email: email,
            timeProvider: timeProvider);

        IdentityResult createResult = await signInManager.UserManager.CreateAsync(user);
        if (!createResult.Succeeded)
        {
            LogExternalLoginFailed(loginProvider, $"Failed to create user: {string.Join(", ", createResult.Errors.Select(e => e.Description))}");
            Response.Cookies.Delete("ExternalLoginState");
            return Redirect($"{authUrl}/login?error=external_login_failed");
        }

        if (emailVerified)
        {
            string token = await signInManager.UserManager.GenerateEmailConfirmationTokenAsync(user);
            await signInManager.UserManager.ConfirmEmailAsync(user, token);
        }

        IdentityResult addLoginResult = await signInManager.UserManager.AddLoginAsync(
            user, new UserLoginInfo(loginProvider, providerKey, loginProvider));

        if (!addLoginResult.Succeeded)
        {
            LogExternalLoginFailed(loginProvider, "Failed to add external login to new user");
            Response.Cookies.Delete("ExternalLoginState");
            return Redirect($"{authUrl}/login?error=external_login_failed");
        }

        await messageBus.PublishAsync(new UserRegisteredEvent
        {
            UserId = user.Id,
            Email = user.Email!,
            FirstName = user.FirstName,
            LastName = user.LastName,
            PhoneNumber = null
        });

        if (emailVerified)
        {
            await messageBus.PublishAsync(new EmailVerifiedEvent
            {
                UserId = user.Id,
                Email = user.Email!,
                FirstName = user.FirstName,
                LastName = user.LastName
            });
        }
        else
        {
            string token = await signInManager.UserManager.GenerateEmailConfirmationTokenAsync(user);
            string verifyUrl = $"{authUrl}/verify-email/confirm?token={Uri.EscapeDataString(token)}&email={Uri.EscapeDataString(user.Email!)}";

            if (!string.IsNullOrEmpty(validatedReturnUrl) && validatedReturnUrl != authUrl)
            {
                verifyUrl += $"&returnUrl={Uri.EscapeDataString(validatedReturnUrl)}";
            }

            LogEmailVerificationRequested(user.Email!);

            await messageBus.PublishAsync(new EmailVerificationRequestedEvent
            {
                UserId = user.Id,
                Email = user.Email!,
                FirstName = user.FirstName,
                VerifyUrl = verifyUrl
            });
        }

        OrgMfaPolicyResult? newUserOrgPolicy = await orgMfaPolicyService.CheckAsync(user.Id, HttpContext.RequestAborted);
        if (newUserOrgPolicy is { RequiresMfa: true })
        {
            user.SetMfaGraceDeadline(timeProvider.GetUtcNow().AddDays(14));
            await signInManager.UserManager.UpdateAsync(user);
        }

        await signInManager.SignInAsync(user, isPersistent: false);
        Response.Cookies.Delete("ExternalLoginState");

        return Redirect(validatedReturnUrl);
    }
}
