namespace Wallow.Identity.Application.Interfaces;

/// <summary>
/// Manages user-owned API keys scoped to one organization.
/// </summary>
public interface IApiKeyService
{
    /// <summary>
    /// Creates a new API key for a user/tenant.
    /// </summary>
    /// <param name="name">Friendly name for the key</param>
    /// <param name="userId">The user ID this key belongs to</param>
    /// <param name="tenantId">The tenant ID this key is scoped to</param>
    /// <param name="scopes">Permission scopes; null stores an empty scope list</param>
    /// <param name="expiresAt">Optional expiration date</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The full API key, returned only at creation; store it securely.</returns>
    Task<ApiKeyCreateResult> CreateApiKeyAsync(
        string name,
        Guid userId,
        Guid tenantId,
        IEnumerable<string>? scopes = null,
        DateTimeOffset? expiresAt = null,
        CancellationToken ct = default);

    /// <summary>
    /// Validates an API key and returns its metadata if valid.
    /// </summary>
    Task<ApiKeyValidationResult> ValidateApiKeyAsync(string apiKey, CancellationToken ct = default);

    /// <summary>
    /// Lists unrevoked keys for the owner and tenant, including expired keys. Returns metadata only.
    /// </summary>
    Task<IReadOnlyList<ApiKeyMetadata>> ListApiKeysAsync(Guid userId, Guid tenantId, CancellationToken ct = default);

    /// <summary>
    /// Counts unrevoked and unexpired keys across the user's organizations.
    /// </summary>
    Task<int> GetApiKeyCountAsync(Guid userId, CancellationToken ct = default);

    /// <summary>
    /// Revokes a key belonging to the user in the current tenant.
    /// </summary>
    Task<bool> RevokeApiKeyAsync(string keyId, Guid userId, CancellationToken ct = default);
}

public sealed record ApiKeyCreateResult(
    bool Success,
    string? KeyId,
    string? ApiKey,  // The full key - only returned on creation
    string? Prefix,  // "sk_live_" plus the first 8 secret characters
    string? Error)
{
    public ApiKeyCreationFailure? Failure { get; private init; }

    public static ApiKeyCreateResult Rejected(ApiKeyCreationFailure failure, string? detail) =>
        new(false, null, null, null, detail) { Failure = failure };

    public override string ToString() => $"API key issuance (Success = {Success}, KeyId = {KeyId})";
}

public enum ApiKeyCreationFailure
{
    InvalidScopes,
    InsufficientPermissions,
    LimitReached,
    StoreUnavailable
}

public sealed record ApiKeyValidationResult(
    bool IsValid,
    string? KeyId,
    Guid? UserId,
    Guid? TenantId,
    IReadOnlyList<string>? Scopes,
    string? Error);

/// <summary>
/// API key metadata (does not include the actual key).
/// </summary>
public sealed record ApiKeyMetadata(
    string KeyId,
    string Name,
    string Prefix,
    Guid UserId,
    Guid TenantId,
    IReadOnlyList<string> Scopes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? LastUsedAt);
