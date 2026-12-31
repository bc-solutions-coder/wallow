using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using StackExchange.Redis;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class AccountController
{
    /// <summary>
    /// Exchange a sign-in ticket for a browser cookie.
    /// </summary>
    /// <remarks>
    /// Available without authentication and intended for browser navigation. Accepts a signInTicket issued within 60
    /// seconds, consumes it once, and sets the Identity sign-in cookie with its requested persistence. Redirects to a
    /// local returnUrl or an allowed absolute origin, falling back to the authentication app.
    /// </remarks>
    /// <param name="ticket">The signInTicket returned by login, MFA verification, or passwordless verification.</param>
    /// <param name="returnUrl">Optional local route or allowed absolute return destination.</param>
    /// <param name="clientId">Optional OIDC client identifier used to restrict allowed redirect origins.</param>
    [HttpGet("exchange-ticket")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status302Found)]
    public async Task<IActionResult> ExchangeTicket(
        [FromQuery] string ticket,
        [FromQuery] string? returnUrl,
        [FromQuery] string? clientId = null)
    {
        LogExchangeTicketRequest(!string.IsNullOrEmpty(returnUrl));

        SignInTicketPayload? payload = ValidateSignInTicket(ticket);
        if (payload is null)
        {
            LogExchangeTicketInvalid();
            return this.Problem(IdentityErrors.AuthTicketInvalid);
        }

        LogExchangeTicketValidated(payload.Email, payload.Jti);

        // Atomically reserve the ticket id in Redis for longer than the ticket lifetime.
        IDatabase redisDb = redis.GetDatabase();
        bool wasSet = await redisDb.StringSetAsync($"ticket:used:{payload.Jti}", "1", TimeSpan.FromSeconds(90), false, When.NotExists);
        if (!wasSet)
        {
            LogExchangeTicketAlreadyUsed(payload.Jti);
            return this.Problem(IdentityErrors.AuthTicketAlreadyUsed);
        }

        WallowUser? user = await signInManager.UserManager.FindByEmailAsync(payload.Email);
        if (user is not { IsActive: true } || await signInManager.UserManager.IsLockedOutAsync(user))
        {
            LogExchangeTicketUserNotFound(payload.Email);
            return this.Problem(IdentityErrors.AuthTicketInvalid);
        }

        await signInManager.SignInAsync(user, isPersistent: payload.RememberMe);
        LogExchangeTicketSignedIn(payload.Email, user.Id);

        // Permit local routes and allowed absolute origins; otherwise return to AuthUrl.
        if (!string.IsNullOrEmpty(returnUrl)
            && (Url.IsLocalUrl(returnUrl) || await redirectUriValidator.IsAllowedAsync(returnUrl, clientId)))
        {
            LogExchangeTicketRedirecting();
            return Redirect(returnUrl);
        }

        string authUrl = GetRequiredAuthUrl();
        LogExchangeTicketNoReturnUrl();
        return Redirect(authUrl);
    }
}
