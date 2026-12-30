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
    /// Redirect the browser to an external sign-in provider.
    /// </summary>
    /// <remarks>
    /// Available without authentication and intended for browser navigation. The provider must be a configured
    /// authentication scheme, and returnUrl must use an allowed origin. The challenge carries client context through
    /// the provider callback.
    /// </remarks>
    /// <param name="provider">A scheme name returned by external-providers.</param>
    /// <param name="returnUrl">Absolute destination on an allowed redirect origin.</param>
    /// <param name="clientId">Optional OIDC client identifier used to restrict allowed redirect origins.</param>
    [HttpGet("external-login")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status302Found)]
    public async Task<IActionResult> ExternalLogin(
        [FromQuery] string provider,
        [FromQuery] string returnUrl,
        [FromQuery] string? clientId = null)
    {
        if (string.IsNullOrEmpty(provider))
        {
            return this.Problem(IdentityErrors.AuthProviderRequired);
        }

        AuthenticationScheme? scheme = await authSchemeProvider.GetSchemeAsync(provider);
        if (scheme is null)
        {
            return this.Problem(IdentityErrors.AuthProviderUnsupported);
        }

        string authUrl = GetRequiredAuthUrl();

        if (string.IsNullOrEmpty(returnUrl) || !await redirectUriValidator.IsAllowedAsync(returnUrl, clientId))
        {
            return Redirect($"{authUrl}/error?reason=invalid_redirect_uri");
        }

        string callbackUrl = Url.Action(nameof(ExternalLoginCallback), new { returnUrl })!;
        // Allow a custom SignInManager to return no authentication properties.
        AuthenticationProperties properties =
            signInManager.ConfigureExternalAuthenticationProperties(provider, callbackUrl)
            ?? new AuthenticationProperties { RedirectUri = callbackUrl };

        // Carry client context in authentication properties across the external challenge.
        if (!string.IsNullOrEmpty(clientId))
        {
            properties.Items[ExternalLoginClientIdKey] = clientId;
        }

        return Challenge(properties, provider);
    }
}
