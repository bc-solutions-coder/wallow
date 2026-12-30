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
    /// Check a password and begin browser sign-in.
    /// </summary>
    /// <remarks>
    /// Available without authentication. Success returns a signInTicket valid for 60 seconds for browser navigation
    /// to exchange-ticket, rather than an access token. MFA challenge or enrollment requirements can instead set a
    /// five-minute partial-auth cookie and return the corresponding flags. RememberMe controls the eventual sign-in
    /// cookie persistence; failed password attempts count toward account lockout.
    /// </remarks>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AccountLoginResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> Login([FromBody] AccountLoginRequest request, CancellationToken ct)
    {
        LogLoginAttempt(request.Email);
        string? ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();

        WallowUser? user = await signInManager.UserManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            LogLoginUserNotFound(request.Email);

            // Authentication audit events have no organization until token issuance selects one.
            await messageBus.PublishAsync(new UserLoginFailedEvent
            {
                UserId = Guid.Empty,
                IpAddress = ipAddress,
                Reason = "account_not_found"
            });
            return this.Problem(IdentityErrors.AuthInvalidCredentials);
        }

        Microsoft.AspNetCore.Identity.SignInResult result = await signInManager.CheckPasswordSignInAsync(
            user, request.Password, lockoutOnFailure: true);

        if (result.Succeeded)
        {
            LogLoginPasswordValid(user.Email!);

            if (user.MfaEnabled && !await mfaExemptionChecker.IsExemptAsync(user, ct))
            {
                LogLoginMfaRequired(user.Email!);
                await mfaPartialAuthService.IssuePartialCookieAsync(
                    new MfaPartialAuthPayload(user.Id.ToString(), user.Email!, "password", request.RememberMe, timeProvider.GetUtcNow()),
                    ct);
                return Ok(new { succeeded = false, mfaRequired = true });
            }

            OrgMfaPolicyResult? orgPolicy = await orgMfaPolicyService.CheckAsync(user.Id, ct);
            if (orgPolicy is { RequiresMfa: true })
            {
                if (orgPolicy.IsInGracePeriod)
                {
                    LogLoginMfaGracePeriod(user.Email!);
                    // Grace permits full sign-in while enrollment remains required.
                    await messageBus.PublishAsync(new UserLoginSucceededEvent
                    {
                        UserId = user.Id,
                        IpAddress = ipAddress
                    });
                    string graceTicket = CreateSignInTicket(user.Email!, request.RememberMe);
                    return Ok(new { succeeded = true, mfaEnrollmentRequired = true, mfaGraceDeadline = user.MfaGraceDeadline, signInTicket = graceTicket });
                }

                LogLoginMfaEnrollmentRequired(user.Email!);

                await mfaPartialAuthService.IssuePartialCookieAsync(
                    new MfaPartialAuthPayload(user.Id.ToString(), user.Email!, "password", request.RememberMe, timeProvider.GetUtcNow()),
                    ct);
                return Ok(new { succeeded = false, mfaEnrollmentRequired = true });
            }

            await messageBus.PublishAsync(new UserLoginSucceededEvent
            {
                UserId = user.Id,
                IpAddress = ipAddress
            });
            string ticket = CreateSignInTicket(user.Email!, request.RememberMe);
            LogLoginSucceededWithTicket(user.Email!);
            return Ok(new { succeeded = true, signInTicket = ticket });
        }

        if (result.IsLockedOut)
        {
            await messageBus.PublishAsync(new UserAccountLockedOutEvent
            {
                UserId = user.Id,
                IpAddress = ipAddress
            });
            return this.Problem(IdentityErrors.AuthLockedOut);
        }

        if (result.IsNotAllowed)
        {
            return this.Problem(IdentityErrors.AuthEmailNotConfirmed);
        }

        await messageBus.PublishAsync(new UserLoginFailedEvent
        {
            UserId = user.Id,
            IpAddress = ipAddress,
            Reason = "invalid_credentials"
        });
        return this.Problem(IdentityErrors.AuthInvalidCredentials);
    }
}
