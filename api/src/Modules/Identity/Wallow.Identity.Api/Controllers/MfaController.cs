using System.Security.Cryptography;
using System.Text.Json;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Extensions;
using Wolverine;

namespace Wallow.Identity.Api.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/identity/mfa")]
[Authorize]
public sealed partial class MfaController(
    IMfaService mfaService,
    IMfaPartialAuthService mfaPartialAuthService,
    IMfaLockoutService mfaLockoutService,
    UserManager<WallowUser> userManager,
    IMessageBus messageBus,
    IDataProtectionProvider dataProtectionProvider,
    ILogger<MfaController> logger) : ControllerBase
{
    private string GetUserIdClaim() =>
        User.GetUserId()
        ?? throw new InvalidOperationException("User ID claim not found.");

    /// <summary>
    /// Uses the principal user id when present, otherwise a valid MFA partial-auth cookie.
    /// </summary>
    private async Task<string?> ResolveEnrollmentUserIdAsync(CancellationToken ct)
    {
        string? userId = User.GetUserId();
        if (userId is not null)
        {
            return userId;
        }

        MfaPartialAuthPayload? partial = await mfaPartialAuthService.ValidatePartialCookieAsync(ct);
        return partial?.UserId;
    }

    private static readonly TimeSpan _enrollmentTokenLifetime = TimeSpan.FromSeconds(60);
    private const string EnrollmentTokenPurpose = "Wallow.Identity.MfaEnrollmentToken";

    private string CreateEnrollmentToken(string userId, string email)
    {
        ITimeLimitedDataProtector protector = dataProtectionProvider
            .CreateProtector(EnrollmentTokenPurpose)
            .ToTimeLimitedDataProtector();

        EnrollmentTokenPayload payload = new(userId, email);
        string json = JsonSerializer.Serialize(payload);
        return protector.Protect(json, _enrollmentTokenLifetime);
    }

    private EnrollmentTokenPayload? ValidateEnrollmentToken(string token)
    {
        try
        {
            ITimeLimitedDataProtector protector = dataProtectionProvider
                .CreateProtector(EnrollmentTokenPurpose)
                .ToTimeLimitedDataProtector();

            string json = protector.Unprotect(token);
            return JsonSerializer.Deserialize<EnrollmentTokenPayload>(json);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            LogEnrollmentTokenValidationFailed(ex.Message);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Enrollment token issued for user {UserId}")]
    private partial void LogEnrollmentTokenIssued(string userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Enrollment token validation failed: {Reason}")]
    private partial void LogEnrollmentTokenValidationFailed(string reason);
}

public sealed record MfaConfirmRequest(string Secret, string Code);
public sealed record MfaDisableRequest(string Password);
public sealed record MfaRegenerateBackupCodesRequest(string Password);
public sealed record EnrollmentTokenPayload(string UserId, string Email);
