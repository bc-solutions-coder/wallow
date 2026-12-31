using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Policies.CreateApiKey;
using Wallow.Shared.Contracts.Identity;

namespace Wallow.Identity.Application.ApiKeys.CreateApiKey;

public sealed class CreateApiKeyWorkflow(IApiKeyService issuer, IScopeSubsetValidator scopeSubsetValidator)
{
    public async Task<ApiKeyCreateResult> ExecuteAsync(
        string name,
        Guid owner,
        Guid tenant,
        IReadOnlyList<string>? scopes,
        DateTimeOffset? expiresAt,
        IReadOnlySet<string> permissions,
        string? callerClientId,
        CancellationToken ct)
    {
        if (scopes is { Count: > 0 })
        {
            string[] unknown = ApiKeyCreationPolicy.UnknownScopes(scopes, ApiScopes.ValidScopes);
            if (unknown.Length > 0)
            {
                return ApiKeyCreateResult.Rejected(ApiKeyCreationFailure.InvalidScopes,
                    $"The following scopes are not valid: {string.Join(", ", unknown)}.");
            }

            string? denied = ApiKeyCreationPolicy.FirstDeniedScope(scopes, permissions);
            if (denied is not null)
            {
                return ApiKeyCreateResult.Rejected(ApiKeyCreationFailure.InsufficientPermissions,
                    $"Scope '{denied}' exceeds your current permissions.");
            }

            if (callerClientId?.StartsWith("sa-", StringComparison.Ordinal) == true)
            {
                ScopeValidationResult subset = await scopeSubsetValidator.ValidateAsync(callerClientId, scopes, ct);
                if (!subset.IsSuccess)
                {
                    return ApiKeyCreateResult.Rejected(ApiKeyCreationFailure.InsufficientPermissions, subset.ErrorMessage);
                }
            }
        }

        return await issuer.CreateApiKeyAsync(name, owner, tenant, scopes, expiresAt, ct);
    }
}
