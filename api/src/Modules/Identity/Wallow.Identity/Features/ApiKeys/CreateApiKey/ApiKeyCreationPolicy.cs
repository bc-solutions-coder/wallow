namespace Wallow.Identity.Domain.Policies.CreateApiKey;

public readonly record struct ApiKeyQuotaDecision(bool Allowed, int Limit);

public static class ApiKeyCreationPolicy
{
    public static ApiKeyQuotaDecision CheckQuota(int active, int limit) => new(active < limit, limit);
}
