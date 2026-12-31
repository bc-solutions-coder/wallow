using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Application.Helpers;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Policies.ExternalLoginCallback;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class AccountController
{
    /// <summary>
    /// Complete the external provider callback.
    /// </summary>
    /// <remarks>
    /// Consumes the external authentication state created by external-login and redirects the browser. An existing
    /// provider link can establish sign-in or require MFA; a verified provider email can link an existing account.
    /// New registrations receive a temporary ExternalLoginState cookie and continue to the terms page. Invalid return
    /// destinations fall back to the configured authentication app.
    /// </remarks>
    /// <param name="returnUrl">Destination carried through the external sign-in flow.</param>
    /// <param name="clientId">Optional client identifier; falls back to the value stored in external authentication state.</param>
    [HttpGet("external-login-callback")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status302Found)]
    public async Task<IActionResult> ExternalLoginCallback(
        [FromQuery] string returnUrl,
        [FromQuery] string? clientId = null)
    {
        string authUrl = GetRequiredAuthUrl();

        // Read the stashed client id before applying its redirect-origin allow-list.
        ExternalLoginInfo? info = await signInManager.GetExternalLoginInfoAsync();
        if (info is null)
        {
            LogExternalLoginFailed("unknown", "No external login info available");
            return Redirect($"{authUrl}/login?error=external_login_failed");
        }

        string? flowClientId = !string.IsNullOrEmpty(clientId)
            ? clientId
            : GetStashedClientId(info.AuthenticationProperties);
        string clientIdQuery = BuildClientIdQuery(flowClientId);

        if (string.IsNullOrEmpty(returnUrl) || !await redirectUriValidator.IsAllowedAsync(returnUrl, flowClientId))
        {
            returnUrl = authUrl;
        }

        // Attempt sign-in through an existing provider link.
        Microsoft.AspNetCore.Identity.SignInResult signInResult = await signInManager.ExternalLoginSignInAsync(
            info.LoginProvider, info.ProviderKey, isPersistent: false, bypassTwoFactor: true);

        if (signInResult.Succeeded)
        {
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

            string? signedInEmail = ExternalLoginClaimsHelper.ExtractEmail(info.Principal.Claims);
            WallowUser? signedInUser = signedInEmail is not null
                ? await signInManager.UserManager.FindByEmailAsync(signedInEmail)
                : null;

            return signedInUser is null
                ? Redirect(returnUrl)
                : await FinishExternalSignInAsync(signedInUser, signedInEmail!, info.LoginProvider, returnUrl,
                    flowClientId, alreadySignedIn: true);
        }

        string? email = ExternalLoginClaimsHelper.ExtractEmail(info.Principal.Claims);
        if (string.IsNullOrEmpty(email))
        {
            LogExternalLoginFailed(info.LoginProvider, "No email claim from provider");
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return Redirect($"{authUrl}/login?error=external_login_failed");
        }

        bool emailVerified = ExternalLoginClaimsHelper.IsEmailVerified(info.Principal.Claims);

        // Link an existing account only when the provider reports a verified email.
        WallowUser? existingUser = await signInManager.UserManager.FindByEmailAsync(email);
        if (existingUser is not null && emailVerified)
        {
            IdentityResult addLoginResult = await signInManager.UserManager.AddLoginAsync(existingUser, info);
            if (addLoginResult.Succeeded)
            {
                await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
                return await FinishExternalSignInAsync(existingUser, email, info.LoginProvider, returnUrl,
                    flowClientId, alreadySignedIn: false);
            }

            LogExternalLoginFailed(info.LoginProvider, "Failed to link external login to existing account");
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            return Redirect($"{authUrl}/login?error=external_login_failed");
        }

        // Defer account creation until terms are accepted.
        (string firstName, string lastName) = ExternalLoginClaimsHelper.ExtractName(info.Principal.Claims, email);

        IDataProtector protector = dataProtectionProvider.CreateProtector("ExternalLogin");
        ExternalLoginStatePayload state = new()
        {
            LoginProvider = info.LoginProvider,
            ProviderKey = info.ProviderKey,
            Email = email,
            FirstName = firstName,
            LastName = lastName,
            EmailVerified = emailVerified
        };
        string cookieValue = protector.Protect(JsonSerializer.Serialize(state));

        Response.Cookies.Append("ExternalLoginState", cookieValue, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            MaxAge = TimeSpan.FromMinutes(10),
            IsEssential = true
        });

        await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);

        string encodedReturnUrl = Uri.EscapeDataString(returnUrl);
        string encodedEmail = Uri.EscapeDataString(email);
        string encodedName = Uri.EscapeDataString($"{firstName} {lastName}");
        return Redirect($"{authUrl}/accept-terms?returnUrl={encodedReturnUrl}&email={encodedEmail}&name={encodedName}{clientIdQuery}");
    }

    private async Task<IActionResult> FinishExternalSignInAsync(WallowUser user, string email, string provider,
        string destination, string? clientId, bool alreadySignedIn)
    {
        CancellationToken ct = HttpContext.RequestAborted;
        bool enrolled = user.MfaEnabled;
        bool exempt = enrolled && await mfaExemptionChecker.IsExemptAsync(user, ct);
        OrgMfaPolicyResult? organization = enrolled ? null : await orgMfaPolicyService.CheckAsync(user.Id, ct);

        if (ExternalSignInPolicy.RequiresChallenge(enrolled, exempt,
            organization?.RequiresMfa == true, organization?.IsInGracePeriod == true))
        {
            // A prior provider link uses ExternalLoginSignInAsync, which has already set a full cookie.
            if (alreadySignedIn)
            {
                await HttpContext.SignOutAsync();
            }

            await mfaPartialAuthService.IssuePartialCookieAsync(
                new MfaPartialAuthPayload(user.Id.ToString(), email, $"external:{provider}", false, timeProvider.GetUtcNow()), ct);
            string encodedReturn = Uri.EscapeDataString(destination);
            return Redirect($"{GetRequiredAuthUrl()}/mfa/challenge?returnUrl={encodedReturn}{BuildClientIdQuery(clientId)}");
        }

        if (!alreadySignedIn)
        {
            await signInManager.SignInAsync(user, isPersistent: false);
        }

        return Redirect(destination);
    }
}
