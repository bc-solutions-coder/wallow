namespace Wallow.Identity.Api.Contracts.Requests;

/// <summary>
/// Rotates the secret. RevokeActiveTokens also requests revocation of issued client tokens.
/// </summary>
public record RotateOrganizationClientSecretRequest(bool RevokeActiveTokens = false);
