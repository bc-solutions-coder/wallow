using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Domain.Policies.CreateApiKey;

public readonly record struct ApiKeyQuotaDecision(bool Allowed, int Limit);

public static class ApiKeyCreationPolicy
{
    public static string[] UnknownScopes(IReadOnlyList<string> scopes, IReadOnlySet<string> knownScopes) =>
        scopes.Where(scope => !knownScopes.Contains(scope)).ToArray();

    public static string? FirstDeniedScope(IReadOnlyList<string> scopes, IReadOnlySet<string> permissions) =>
        scopes.FirstOrDefault(scope => ScopePermissionMapper.MapScopeToPermission(scope) is { } required &&
            !permissions.Contains(required));

    public static ApiKeyQuotaDecision CheckQuota(int active, int limit) => new(active < limit, limit);
}
