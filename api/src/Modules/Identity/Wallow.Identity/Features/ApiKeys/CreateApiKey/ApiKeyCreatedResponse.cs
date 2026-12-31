namespace Wallow.Identity.Api.Contracts.Responses;

/// <summary>
/// Creation response containing the plaintext key, returned only once.
/// </summary>
public sealed record ApiKeyCreatedResponse(
    string KeyId,
    string ApiKey,
    string Prefix,
    string Name,
    IReadOnlyList<string> Scopes,
    DateTimeOffset? ExpiresAt);
