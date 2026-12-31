using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Identity.Infrastructure.Options;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Contracts.RateLimiting;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Results;
using Wolverine;

namespace Wallow.Identity.Infrastructure.Services;

public sealed partial class PasswordlessService : IPasswordlessService
{
    private const string RateLimitKeyPrefix = "pwdless:rate:";

    private readonly IIdentityMailIssuer _mail;
    private readonly IFixedWindowCounter _counter;
    private readonly IMessageBus _messageBus;
    private readonly UserManager<WallowUser> _userManager;
    private readonly PasswordlessOptions _options;
    private readonly ILogger<PasswordlessService> _logger;

    public PasswordlessService(
        IIdentityMailIssuer mail,
        IMessageBus messageBus,
        UserManager<WallowUser> userManager,
        IOptions<PasswordlessOptions> options,
        ILogger<PasswordlessService> logger,
        IFixedWindowCounter counter)
    {
        _mail = mail;
        _counter = counter;
        _messageBus = messageBus;
        _userManager = userManager;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<Result> SendMagicLinkAsync(string email, CancellationToken ct, string? returnUrl = null, string? clientId = null)
    {
        Result throttle = await CheckRateLimitAsync(email);
        if (throttle.IsFailure)
        {
            return throttle;
        }

        WallowUser? user = await _userManager.FindByEmailAsync(email);
        if (user is not { IsActive: true, Email: not null } || await _userManager.IsLockedOutAsync(user))
        {
            // Return success to avoid email enumeration
            LogUserNotFound(email);
            return Result.Success();
        }

        Guid operation = Guid.NewGuid();
        string token = $"{operation:N}.{Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32))}";
        await _messageBus.PublishAsync(await _mail.PrepareAsync(new MagicLinkRequestedEvent
        {
            EventId = operation,
            UserId = user.Id,
            Email = user.Email,
            Token = token,
            ReturnUrl = returnUrl,
            ClientId = clientId
        }, user, token));

        LogMagicLinkSent(email);
        return Result.Success();
    }

    public async Task<Result<IdentityMailClaim>> ValidateMagicLinkAsync(string token, CancellationToken ct)
    {
        string[] parts = token.Split('.', 2);
        if (parts.Length != 2 || !Guid.TryParseExact(parts[0], "N", out Guid operation))
        {
            return Result.Failure<IdentityMailClaim>(IdentityErrors.AuthTokenInvalid);
        }

        if ((await _mail.FindAsync(operation, ct))?.Event is not MagicLinkRequestedEvent issued ||
            await _mail.TryClaimAsync(issued.UserId, "MagicLinkRequested", token) is not { } claim ||
            claim.OperationId != operation)
        {
            return Result.Failure<IdentityMailClaim>(IdentityErrors.AuthTokenExpired);
        }

        LogMagicLinkValidated(issued.Email);
        return claim;
    }

    public async Task<Result> SendOtpAsync(string email, CancellationToken ct)
    {
        Result throttle = await CheckRateLimitAsync(email);
        if (throttle.IsFailure)
        {
            return throttle;
        }

        WallowUser? user = await _userManager.FindByEmailAsync(email);
        if (user is not { IsActive: true, Email: not null } || await _userManager.IsLockedOutAsync(user))
        {
            // Return success to avoid email enumeration
            LogUserNotFound(email);
            return Result.Success();
        }

        string code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

        await _messageBus.PublishAsync(await _mail.PrepareAsync(new OtpCodeRequestedEvent
        {
            UserId = user.Id,
            Email = user.Email,
            Code = code
        }, user, code));

        LogOtpSent(email);
        return Result.Success();
    }

    public async Task<Result<IdentityMailClaim>> ValidateOtpAsync(string email, string code, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        WallowUser? user = await _userManager.FindByEmailAsync(email);
        if (user is not { IsActive: true, Email: not null } ||
            await _mail.TryClaimAsync(user.Id, "OtpCodeRequested", code) is not { } claim)
        {
            LogInvalidOtp(email);
            return Result.Failure<IdentityMailClaim>(IdentityErrors.AuthOtpInvalid);
        }

        LogOtpValidated(user.Email);
        return claim;
    }

    /// <summary>
    /// Counts the send against the per-address window and, once the window is exhausted,
    /// fails with <see cref="SharedErrors.RateLimitExceeded"/> carrying the time left on it.
    /// </summary>
    private async Task<Result> CheckRateLimitAsync(string email)
    {
        string rateLimitKey = $"{RateLimitKeyPrefix}{email.Trim().ToLowerInvariant()}";
        long count = await _counter.IncrementAsync(rateLimitKey, _options.RateLimitWindow);

        if (count <= _options.RateLimitMaxRequests)
        {
            return Result.Success();
        }

        LogRateLimited(email);
        TimeSpan retryAfter = await _counter.GetRetryAfterAsync(rateLimitKey, _options.RateLimitWindow);
        return Result.Failure(new Error(SharedErrors.RateLimitExceeded, retryAfter: retryAfter));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Magic link sent to {Email}")]
    private partial void LogMagicLinkSent(string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "Magic link validated for {Email}")]
    private partial void LogMagicLinkValidated(string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "OTP sent to {Email}")]
    private partial void LogOtpSent(string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "OTP validated for {Email}")]
    private partial void LogOtpValidated(string email);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rate limit exceeded for {Email}")]
    private partial void LogRateLimited(string email);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Invalid OTP code for {Email}")]
    private partial void LogInvalidOtp(string email);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Passwordless request for non-existent user {Email}, returning success to prevent enumeration")]
    private partial void LogUserNotFound(string email);
}
