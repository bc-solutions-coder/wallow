using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Infrastructure.Options;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Identity.Infrastructure.Services;

/// <summary>
/// An authenticated, expiring source of mail payloads. A single generation pointer per
/// account and purpose also arbitrates redemption against reissue across API replicas.
/// Never infer a platform audience from missing ambient tenant data.
/// </summary>
public sealed partial class IdentityMailVault(
    IConnectionMultiplexer connection,
    IDataProtectionProvider protection,
    IOptions<PasswordlessOptions> passwordless,
    IOptions<DataProtectionTokenProviderOptions> tokens,
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ILogger<IdentityMailVault> logger,
    TimeProvider clock) : IIdentityMailIssuer
{
    private readonly IDatabase _cache = connection.GetDatabase();
    private readonly IDataProtector _protector = protection.CreateProtector("Wallow.Identity.Mail.v1");

    private static readonly Dictionary<string, Type> _allowed = new Type[]
    {
        typeof(EmailVerificationRequestedEvent), typeof(PasswordResetRequestedEvent),
        typeof(MagicLinkRequestedEvent), typeof(OtpCodeRequestedEvent), typeof(InvitationCreatedEvent),
        typeof(PasswordChangedEvent), typeof(EmailVerifiedEvent), typeof(OrganizationCreatedEvent),
        typeof(OrganizationMemberAddedEvent), typeof(OrganizationMemberRemovedEvent),
        typeof(UserRoleChangedEvent), typeof(AccessRequestedEvent),
        typeof(OrganizationSuspendedByPlatformEvent), typeof(ClientSuspendedByPlatformEvent),
        typeof(OrganizationDeletedEvent)
    }.ToDictionary(type => type.Name[..^"Event".Length], StringComparer.Ordinal);

    private sealed record Stored(string Purpose, DateTime Deadline, JsonElement Payload,
        string? SecurityStamp, string? Credential, bool Managed)
    {
        public override string ToString() => Purpose;
    }

    private static string ReceiptKey(Guid id) => $"identity:mail:receipt:{id:N}";
    private static string CurrentKey(Guid userId, string purpose) => $"identity:mail:current:{userId:N}:{purpose}";

    // The fixed-width timestamp keeps delayed producers from replacing newer requests.
    private static string Generation(IntegrationEvent message) =>
        string.Create(CultureInfo.InvariantCulture, $"{message.OccurredAt.Ticks:D19}:{message.EventId:N}");

    public async Task RecordAsync(IntegrationEvent message, WallowUser? user = null, string? credential = null)
    {
        if (!IsAccountCredential(message) && !configuration.GetValue<bool>("FeatureManagement:Modules.Notifications"))
        {
            return;
        }

        try
        {
            await StoreAsync(message, user, credential);
        }
        catch (Exception ex) when (!IsAccountCredential(message) && message is not InvitationCreatedEvent &&
                                    ex is RedisException or CryptographicException or TimeoutException)
        {
            // A mail outage must not stop audit or revocation consumers. An event with
            // no protected receipt cannot be delivered by Notifications.
            LogUnavailable(logger, message.EventId);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Identity mail receipt unavailable for operation {OperationId}")]
    private static partial void LogUnavailable(ILogger logger, Guid operationId);

    private async Task StoreAsync(IntegrationEvent message, WallowUser? user, string? credential)
    {
        string purpose = message.GetType().Name[..^"Event".Length];
        if (!_allowed.TryGetValue(purpose, out Type? type) || type != message.GetType() || message.EventId == Guid.Empty)
        {
            throw new InvalidOperationException("Unsupported Identity mail operation.");
        }

        DateTime expires = message switch
        {
            MagicLinkRequestedEvent => message.OccurredAt.Add(passwordless.Value.MagicLinkTtl),
            OtpCodeRequestedEvent => message.OccurredAt.Add(passwordless.Value.OtpTtl),
            EmailVerificationRequestedEvent or PasswordResetRequestedEvent =>
                message.OccurredAt.Add(tokens.Value.TokenLifespan),
            InvitationCreatedEvent i => i.ExpiresAt.UtcDateTime,
            _ => message.OccurredAt.AddDays(30)
        };

        IdentityMailReceipt? receipt = Describe(message, purpose, expires,
            configuration.GetValue<bool>("Notifications:ManagedEmail:IdentityEnabled"));
        if (receipt is null || receipt.TenantId == Guid.Empty ||
            (IsAccountCredential(message) && (user is null || receipt.UserId != user.Id ||
             receipt.Recipients.Single() != user.Email || string.IsNullOrEmpty(credential))))
        {
            throw new InvalidOperationException("Identity mail requires a matching account and scope.");
        }

        TimeSpan remaining = expires - clock.GetUtcNow().UtcDateTime;
        if (remaining <= TimeSpan.Zero)
        {
            throw new InvalidOperationException("Expired Identity mail operation.");
        }

        Stored stored = new(purpose, expires, JsonSerializer.SerializeToElement(message, type), user?.SecurityStamp,
            credential, receipt.Managed);
        string protectedData = _protector.Protect(JsonSerializer.Serialize(stored));
        string key = ReceiptKey(message.EventId);
        if (!IsAccountCredential(message))
        {
            if (!await _cache.StringSetAsync(key, protectedData, remaining, When.NotExists))
            {
                throw new InvalidOperationException("Identity mail operation already issued.");
            }
            return;
        }

        // One server-side write, with the same absolute deadline for both keys. A prior
        // request reaching Valkey late cannot reactivate a superseded or consumed code.
        long expiry = new DateTimeOffset(expires, TimeSpan.Zero).ToUnixTimeMilliseconds();
        RedisResult issued = await _cache.ScriptEvaluateAsync("""
            local t = redis.call('TIME')
            local now = tonumber(t[1]) * 1000 + math.floor(tonumber(t[2]) / 1000)
            if now >= tonumber(ARGV[3]) then return 0 end
            local current = redis.call('GET', KEYS[2])
            if current and string.sub(current, 1, 19) > string.sub(ARGV[2], 1, 19) then return 0 end
            if not redis.call('SET', KEYS[1], ARGV[1], 'NX', 'PXAT', ARGV[3]) then return 0 end
            redis.call('SET', KEYS[2], ARGV[2], 'PXAT', ARGV[3])
            return 1
            """, [key, CurrentKey(user!.Id, purpose)], [protectedData, Generation(message), expiry]);
        if ((long)issued != 1)
        {
            throw new InvalidOperationException("Expired, superseded or duplicate Identity mail operation.");
        }
    }

    public async Task<IdentityMailReceipt?> FindAsync(Guid operationId, CancellationToken cancellationToken)
    {
        (IdentityMailReceipt? receipt, _, _) = await ReadAsync(operationId, cancellationToken);
        return receipt;
    }

    private async Task<(IdentityMailReceipt? Receipt, string? Credential, string? SecurityStamp)> ReadAsync(
        Guid operationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? data = await _cache.StringGetAsync(ReceiptKey(operationId));
        if (string.IsNullOrEmpty(data))
        {
            return default;
        }

        Stored? stored;
        IntegrationEvent? message;
        try
        {
            stored = JsonSerializer.Deserialize<Stored>(_protector.Unprotect(data));
            if (stored is null || stored.Deadline <= clock.GetUtcNow().UtcDateTime ||
                !_allowed.TryGetValue(stored.Purpose, out Type? type))
            {
                return default;
            }
            message = stored.Payload.Deserialize(type) as IntegrationEvent;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return default;
        }

        if (message is null || message.EventId != operationId)
        {
            return default;
        }

        IdentityMailReceipt? receipt = Describe(message, stored.Purpose, stored.Deadline, stored.Managed);
        if (receipt is null || receipt.TenantId == Guid.Empty)
        {
            return default;
        }

        if (IsAccountCredential(message))
        {
            if (receipt.UserId is not { } id || !await IsCurrentAccountAsync(id, receipt, stored) ||
                await _cache.StringGetAsync(CurrentKey(id, stored.Purpose)) != Generation(message))
            {
                return default;
            }
        }
        else if (message is InvitationCreatedEvent issued)
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            IInvitationRepository invitations = scope.ServiceProvider.GetRequiredService<IInvitationRepository>();
            Invitation? invitation = await invitations.GetByTokenAsync(issued.Token, cancellationToken);
            if (invitation is not { Status: InvitationStatus.Pending } ||
                invitation.Id.Value != issued.InvitationId || invitation.TenantId.Value != issued.TenantId ||
                invitation.Email != issued.Email || invitation.ExpiresAt <= clock.GetUtcNow())
            {
                return default;
            }
        }

        return stored.Deadline > clock.GetUtcNow().UtcDateTime ? (receipt, stored.Credential, stored.SecurityStamp) : default;
    }

    private async Task<bool> IsCurrentAccountAsync(Guid id, IdentityMailReceipt receipt, Stored stored)
    {
        // A fresh scope prevents a tracked user from masking password, email or stamp changes.
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        UserManager<WallowUser> users = scope.ServiceProvider.GetRequiredService<UserManager<WallowUser>>();
        WallowUser? user = await users.FindByIdAsync(id.ToString());
        if (user is not { IsActive: true } || user.SecurityStamp != stored.SecurityStamp ||
            (receipt.Event is MagicLinkRequestedEvent or OtpCodeRequestedEvent && await users.IsLockedOutAsync(user)) ||
            !string.Equals(user.Email, receipt.Recipients.Single(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return receipt.Event switch
        {
            EmailVerificationRequestedEvent => !user.EmailConfirmed && await users.VerifyUserTokenAsync(
                user, users.Options.Tokens.EmailConfirmationTokenProvider,
                UserManager<WallowUser>.ConfirmEmailTokenPurpose, stored.Credential!),
            PasswordResetRequestedEvent => user.EmailConfirmed && await users.VerifyUserTokenAsync(
                user, users.Options.Tokens.PasswordResetTokenProvider,
                UserManager<WallowUser>.ResetPasswordTokenPurpose, stored.Credential!),
            _ => true
        };
    }

    private static bool IsAccountCredential(IntegrationEvent message) =>
        message is MagicLinkRequestedEvent or OtpCodeRequestedEvent or EmailVerificationRequestedEvent or PasswordResetRequestedEvent;

    private static IdentityMailReceipt? Describe(IntegrationEvent message, string purpose, DateTime expires, bool managed)
    {
        IdentityMailReceipt Receipt(Guid? tenantId, IReadOnlyList<string> addresses, Guid? userId = null) =>
            new(message.EventId, purpose, tenantId, expires, message, addresses, userId, managed);

        return message switch
        {
            MagicLinkRequestedEvent { TenantId: null } m => Receipt(null, [m.Email], m.UserId),
            OtpCodeRequestedEvent { TenantId: null } m => Receipt(null, [m.Email], m.UserId),
            EmailVerificationRequestedEvent { TenantId: null } m => Receipt(null, [m.Email], m.UserId),
            PasswordResetRequestedEvent { TenantId: null } m => Receipt(null, [m.Email], m.UserId),
            EmailVerifiedEvent { TenantId: null } m => Receipt(null, [m.Email], m.UserId),
            PasswordChangedEvent { TenantId: null } m => Receipt(null, [m.Email], m.UserId),
            InvitationCreatedEvent m => Receipt(m.TenantId, [m.Email]),
            OrganizationCreatedEvent m => Receipt(m.TenantId,
                string.IsNullOrWhiteSpace(m.CreatorEmail) ? [] : [m.CreatorEmail], m.CreatorUserId),
            OrganizationMemberAddedEvent m => Receipt(m.TenantId, [m.Email], m.UserId),
            OrganizationMemberRemovedEvent m => Receipt(m.TenantId, [m.Email], m.UserId),
            UserRoleChangedEvent m => Receipt(m.TenantId, [m.Email], m.UserId),
            AccessRequestedEvent m => Receipt(m.TenantId, m.RecipientEmails),
            OrganizationSuspendedByPlatformEvent m => Receipt(m.TenantId, m.RecipientEmails),
            ClientSuspendedByPlatformEvent m => Receipt(m.OrganizationId, m.RecipientEmails),
            OrganizationDeletedEvent m => Receipt(m.TenantId, m.RecipientEmails),
            _ => null
        };
    }

    public async Task<IdentityMailClaim?> TryClaimAsync(Guid userId, string purpose, string credential)
    {
        string key = CurrentKey(userId, purpose);
        string? current = await _cache.StringGetAsync(key);
        if (current is not { Length: 52 } || !Guid.TryParseExact(current.AsSpan(20), "N", out Guid operation))
        {
            return null;
        }

        (IdentityMailReceipt? receipt, string? expected, string? stamp) = await ReadAsync(operation, CancellationToken.None);
        if (receipt?.UserId != userId || receipt.Purpose != purpose || string.IsNullOrEmpty(expected) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(credential)))
        {
            return null;
        }

        // Only one contender can replace the exact generation it validated. A replacement,
        // a second callback and an expired key all fail this compare-and-set.
        return await SwapAsync(key, current, $"{current}:used")
            ? new IdentityMailClaim(operation, userId, receipt.Recipients.Single(), stamp)
            : null;
    }

    // A rejected new password is retryable, but cannot reinstate a replaced or expired reset.
    public async Task ReleaseClaimAsync(Guid userId, string purpose, Guid operationId)
    {
        string key = CurrentKey(userId, purpose);
        string? current = await _cache.StringGetAsync(key);
        if (current is { Length: 57 } && current.EndsWith($":{operationId:N}:used", StringComparison.Ordinal))
        {
            await SwapAsync(key, current, current[..^5]);
        }
    }

    private async Task<bool> SwapAsync(string key, string expected, string replacement) =>
        (long)await _cache.ScriptEvaluateAsync("""
            if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
            redis.call('SET', KEYS[1], ARGV[2], 'KEEPTTL')
            return 1
            """, [key], [expected, replacement]) == 1;
}
