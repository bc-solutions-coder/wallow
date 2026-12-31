namespace Wallow.Identity.Api.Contracts.Requests;

/// <summary>
/// Replaces application URIs, back-channel settings, and scopes. Null RefreshTokenLifetime
/// preserves the current lifetime; a value in seconds applies to future tokens.
/// </summary>
public record UpdateOrganizationClientRequest(
    IReadOnlyList<string> RedirectUris,
    IReadOnlyList<string> PostLogoutRedirectUris,
    IReadOnlyList<string> Scopes,
    string? BackchannelLogoutUri = null,
    bool BackchannelLogoutSessionRequired = false,
    int? RefreshTokenLifetime = null);
