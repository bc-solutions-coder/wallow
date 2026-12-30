using Wallow.Identity.Domain.Errors;
using Wallow.Identity.Domain.Identity;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Domain.Entities;

/// <summary>
/// Stores an API key hash and its tenant-scoped owner; never the plaintext secret.
/// </summary>
public sealed class ApiKey : AuditableEntity<ApiKeyId>, ITenantScoped
{
    public TenantId TenantId { get; init; }

    public Guid OwnerId { get; private set; }

    /// <summary>
    /// SHA-256 hash of the plaintext API key.
    /// </summary>
    public string HashedKey { get; private set; } = string.Empty;

    /// <summary>
    /// Human-readable label for identifying this key (e.g., "Production Key").
    /// </summary>
    public string DisplayName { get; private set; } = string.Empty;

    public string Prefix { get; private set; } = string.Empty;
    public DateTimeOffset? LastUsedAt { get; private set; }

    private readonly List<string> _scopes = [];

    /// <summary>
    /// Granted OAuth scopes. Creation endpoints validate them against caller permissions
    /// and check the permitted scopes of clients that use the service-account prefix.
    /// </summary>
    public IReadOnlyList<string> Scopes => _scopes.AsReadOnly();

    /// <summary>
    /// Optional expiration date. Null means the key does not expire.
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; private set; }

    public bool IsRevoked { get; private set; }

    // ReSharper disable once UnusedMember.Local
    private ApiKey() { } // EF Core

    private ApiKey(
        TenantId tenantId,
        Guid ownerId,
        string hashedKey,
        string displayName,
        IEnumerable<string> scopes,
        DateTimeOffset? expiresAt,
        Guid createdByUserId,
        TimeProvider timeProvider)
    {
        Id = ApiKeyId.New();
        TenantId = tenantId;
        OwnerId = ownerId;
        HashedKey = hashedKey;
        DisplayName = displayName;
        _scopes.AddRange(scopes);
        ExpiresAt = expiresAt;
        IsRevoked = false;
        SetCreated(timeProvider.GetUtcNow(), createdByUserId);
    }

    public static ApiKey Create(
        TenantId tenantId,
        Guid ownerId,
        string hashedKey,
        string displayName,
        IEnumerable<string> scopes,
        DateTimeOffset? expiresAt,
        Guid createdByUserId,
        TimeProvider timeProvider,
        string prefix = "")
    {
        if (ownerId == Guid.Empty)
        {
            throw new BusinessRuleException(ApiKeysErrors.OwnerIdRequired);
        }

        if (string.IsNullOrWhiteSpace(hashedKey))
        {
            throw new BusinessRuleException(ApiKeysErrors.HashedKeyRequired);
        }

        if (string.IsNullOrWhiteSpace(displayName))
        {
            throw new BusinessRuleException(ApiKeysErrors.ApiKeyDisplayNameRequired);
        }

        return new ApiKey(
            tenantId,
            ownerId,
            hashedKey,
            displayName,
            scopes,
            expiresAt,
            createdByUserId,
            timeProvider)
        {
            Prefix = prefix
        };
    }

    public void Revoke(Guid updatedByUserId, TimeProvider timeProvider)
    {
        if (IsRevoked)
        {
            throw new BusinessRuleException(ApiKeysErrors.ApiKeyAlreadyRevoked);
        }

        IsRevoked = true;
        SetUpdated(timeProvider.GetUtcNow(), updatedByUserId);
    }
}
