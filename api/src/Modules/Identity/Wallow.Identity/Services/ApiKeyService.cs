using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Identity;
using Wallow.Identity.Domain.Policies.CreateApiKey;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Services;

/// <summary>Issues credentials once and checks revocation against Identity's primary database.</summary>
public sealed partial class ApiKeyService(
    IApiKeyRepository apiKeyRepository,
    TimeProvider timeProvider,
    ILogger<ApiKeyService> logger) : IApiKeyService
{
    private const string KeyPrefix = "sk_live_";

    public async Task<ApiKeyCreateResult> CreateApiKeyAsync(
        string name,
        Guid userId,
        Guid tenantId,
        IEnumerable<string>? scopes = null,
        DateTimeOffset? expiresAt = null,
        CancellationToken ct = default)
    {
        string secret = KeyPrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        ApiKey key = ApiKey.Create(
            TenantId.Create(tenantId), userId, Hash(secret), name,
            scopes ?? [], expiresAt, userId, timeProvider, secret[..16]);

        try
        {
            ApiKeyQuotaDecision decision = await apiKeyRepository.TryAddAsync(key, ct);
            if (!decision.Allowed)
            {
                return ApiKeyCreateResult.Rejected(ApiKeyCreationFailure.LimitReached,
                    $"You have reached the maximum of {decision.Limit} API keys per user. Revoke an existing key before creating a new one.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCreationFailed(ex, userId);
            return ApiKeyCreateResult.Rejected(ApiKeyCreationFailure.StoreUnavailable, "Failed to create API key");
        }

        LogCreated(key.Id.Value, userId, tenantId);
        return new ApiKeyCreateResult(true, key.Id.Value.ToString(), secret, key.Prefix, null);
    }

    public async Task<ApiKeyValidationResult> ValidateApiKeyAsync(string apiKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey) || !apiKey.StartsWith(KeyPrefix, StringComparison.Ordinal))
        {
            return Invalid("Invalid API key format");
        }

        ApiKey? key = await apiKeyRepository.GetByHashAsync(Hash(apiKey), ct);
        if (key is null || key.IsRevoked || key.OwnerId == Guid.Empty)
        {
            return Invalid("API key not found");
        }

        if (key.ExpiresAt <= timeProvider.GetUtcNow())
        {
            return Invalid("API key expired");
        }

        // The validation scope is separate from the request. Only the credential selects its tenant.
        apiKeyRepository.UseTenant(key.TenantId.Value);
        if (!await apiKeyRepository.TryRecordUsageAsync(key.Id, ct))
        {
            // Revocation or expiry can occur after the hash lookup.
            return Invalid("API key not found");
        }

        return new ApiKeyValidationResult(true, key.Id.Value.ToString(), key.OwnerId, key.TenantId.Value, key.Scopes, null);
    }

    public async Task<IReadOnlyList<ApiKeyMetadata>> ListApiKeysAsync(Guid userId, Guid tenantId, CancellationToken ct = default)
    {
        List<ApiKey> keys = await apiKeyRepository.ListByOwnerAsync(userId, tenantId, ct);
        return keys.Where(key => !key.IsRevoked)
            .Select(key => new ApiKeyMetadata(key.Id.Value.ToString(), key.DisplayName, key.Prefix,
                userId, tenantId, key.Scopes, key.CreatedAt, key.ExpiresAt, key.LastUsedAt))
            .ToList();
    }

    public Task<int> GetApiKeyCountAsync(Guid userId, CancellationToken ct = default) =>
        apiKeyRepository.CountActiveByOwnerAsync(userId, ct);

    public async Task<bool> RevokeApiKeyAsync(string keyId, Guid userId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(keyId, out Guid id))
        {
            return false;
        }

        ApiKey? key = await apiKeyRepository.GetByIdAsync(new ApiKeyId(id), ct);
        if (key is null || key.OwnerId != userId)
        {
            return false;
        }

        if (!key.IsRevoked)
        {
            await apiKeyRepository.RevokeAsync(key.Id, key.TenantId.Value, userId, ct);
            LogRevoked(id, userId);
        }

        return true;
    }

    private static ApiKeyValidationResult Invalid(string reason) =>
        new(false, null, null, null, null, reason);

    private static string Hash(string secret) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    [LoggerMessage(Level = LogLevel.Information, Message = "Created API key {KeyId} for user {UserId} in tenant {TenantId}")]
    private partial void LogCreated(Guid keyId, Guid userId, Guid tenantId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to create API key for user {UserId}")]
    private partial void LogCreationFailed(Exception exception, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Revoked API key {KeyId} for user {UserId}")]
    private partial void LogRevoked(Guid keyId, Guid userId);
}
