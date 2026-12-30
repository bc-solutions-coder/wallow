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

/// <summary>
/// Browser sign-in, registration, password recovery, and account-verification endpoints.
/// </summary>
[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity/auth")]
[EnableRateLimiting("auth")]
public sealed partial class AccountController(
    SignInManager<WallowUser> signInManager,
    IConfiguration configuration,
    IRedirectUriValidator redirectUriValidator,
    IDataProtectionProvider dataProtectionProvider,
    IAuthenticationSchemeProvider authSchemeProvider,
    IMessageBus messageBus,
    IClientTenantResolver clientTenantResolver,
    IPasswordlessService passwordlessService,
    IMfaExemptionChecker mfaExemptionChecker,
    IMfaService mfaService,
    IMfaPartialAuthService mfaPartialAuthService,
    IOrganizationMfaPolicyService orgMfaPolicyService,
    IMfaLockoutService mfaLockoutService,
    IConnectionMultiplexer redis,
    ILogger<AccountController> logger,
    TimeProvider timeProvider,
    IEmailChangeRateLimiter emailChangeRateLimiter) : ControllerBase
{
    private const string TicketPurpose = "SignInTicket";

    /// <summary>
    /// Authentication-properties key carrying the requesting client through external sign-in.
    /// </summary>
    private const string ExternalLoginClientIdKey = "client_id";

    private static readonly TimeSpan _ticketLifetime = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Reads the requesting client from external authentication properties.
    /// </summary>
    private static string? GetStashedClientId(AuthenticationProperties? properties) =>
        properties is not null && properties.Items.TryGetValue(ExternalLoginClientIdKey, out string? stashed)
            ? stashed
            : null;

    /// <summary>
    /// Appends an escaped client_id query parameter, or nothing when the client id is empty.
    /// </summary>
    private static string BuildClientIdQuery(string? clientId) =>
        string.IsNullOrEmpty(clientId)
            ? string.Empty
            : $"&{ExternalLoginClientIdKey}={Uri.EscapeDataString(clientId)}";

    /// <summary>
    /// Returns Validation.Failed, exposing Identity descriptions only for password-policy errors.
    /// </summary>
    private ProblemResult IdentityValidationProblem(IdentityError failure) =>
        failure.Code.StartsWith("Password", StringComparison.Ordinal)
            ? this.Problem(SharedErrors.ValidationFailed, failure.Description)
            : this.Problem(SharedErrors.ValidationFailed);

    private string GetRequiredAuthUrl() =>
        configuration["AuthUrl"] ?? throw new InvalidOperationException(
            "AuthUrl must be configured in appsettings.json. " +
            "Example: \"AuthUrl\": \"https://auth.yourdomain.com\"");

    private string CreateSignInTicket(string email, bool rememberMe)
    {
        ITimeLimitedDataProtector protector = dataProtectionProvider
            .CreateProtector(TicketPurpose)
            .ToTimeLimitedDataProtector();

        SignInTicketPayload payload = new(email, rememberMe, Guid.NewGuid());
        string json = JsonSerializer.Serialize(payload);
        return protector.Protect(json, _ticketLifetime);
    }

    private SignInTicketPayload? ValidateSignInTicket(string ticket)
    {
        try
        {
            ITimeLimitedDataProtector protector = dataProtectionProvider
                .CreateProtector(TicketPurpose)
                .ToTimeLimitedDataProtector();

            string json = protector.Unprotect(ticket);
            return JsonSerializer.Deserialize<SignInTicketPayload>(json);
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException)
        {
            return null;
        }
    }

    private sealed record ExternalLoginStatePayload
    {
        public required string LoginProvider { get; init; }
        public required string ProviderKey { get; init; }
        public required string Email { get; init; }
        public required string FirstName { get; init; }
        public required string LastName { get; init; }
        public required bool EmailVerified { get; init; }
    }

    private sealed record SignInTicketPayload(string Email, bool RememberMe, Guid Jti);

    [LoggerMessage(Level = LogLevel.Information, Message = "Email verification requested for {Email}")]
    private partial void LogEmailVerificationRequested(string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "Password reset requested for {Email}")]
    private partial void LogPasswordResetRequested(string email);

    [LoggerMessage(Level = LogLevel.Warning, Message = "External login failed for provider {Provider}: {Reason}")]
    private partial void LogExternalLoginFailed(string provider, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "OIDC login attempt for {Email}")]
    private partial void LogLoginAttempt(string email);

    [LoggerMessage(Level = LogLevel.Warning, Message = "OIDC login user not found: {Email}")]
    private partial void LogLoginUserNotFound(string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "OIDC login password valid for {Email}")]
    private partial void LogLoginPasswordValid(string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "OIDC login MFA required for {Email}")]
    private partial void LogLoginMfaRequired(string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "OIDC login MFA grace period active for {Email}")]
    private partial void LogLoginMfaGracePeriod(string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "OIDC login MFA enrollment required (grace expired) for {Email}")]
    private partial void LogLoginMfaEnrollmentRequired(string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "OIDC login succeeded, ticket issued for {Email}")]
    private partial void LogLoginSucceededWithTicket(string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "OIDC exchange-ticket request: returnUrl={ReturnUrl}")]
    private partial void LogExchangeTicketRequest(string? returnUrl);

    [LoggerMessage(Level = LogLevel.Warning, Message = "OIDC exchange-ticket: ticket validation failed (invalid or expired)")]
    private partial void LogExchangeTicketInvalid();

    [LoggerMessage(Level = LogLevel.Information, Message = "OIDC exchange-ticket validated: email={Email}, jti={Jti}")]
    private partial void LogExchangeTicketValidated(string email, Guid jti);

    [LoggerMessage(Level = LogLevel.Warning, Message = "OIDC exchange-ticket already used: jti={Jti}")]
    private partial void LogExchangeTicketAlreadyUsed(Guid jti);

    [LoggerMessage(Level = LogLevel.Warning, Message = "OIDC exchange-ticket user not found: {Email}")]
    private partial void LogExchangeTicketUserNotFound(string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "OIDC exchange-ticket signed in: email={Email}, userId={UserId}")]
    private partial void LogExchangeTicketSignedIn(string email, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "OIDC exchange-ticket redirecting to returnUrl={ReturnUrl}")]
    private partial void LogExchangeTicketRedirecting(string returnUrl);

    [LoggerMessage(Level = LogLevel.Information, Message = "OIDC exchange-ticket no valid returnUrl, redirecting to authUrl={AuthUrl}")]
    private partial void LogExchangeTicketNoReturnUrl(string authUrl);
}
