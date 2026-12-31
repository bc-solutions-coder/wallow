namespace Wallow.Identity.Api.Contracts.Responses;

/// <summary>
/// API key metadata without the plaintext secret.
/// </summary>
public sealed record ApiKeyResponse(
    string KeyId,
    string Name,
    string Prefix,
    IReadOnlyList<string> Scopes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? LastUsedAt);
