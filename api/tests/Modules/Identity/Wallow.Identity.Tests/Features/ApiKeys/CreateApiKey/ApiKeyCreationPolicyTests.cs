using Wallow.Identity.Domain.Policies.CreateApiKey;
using Wallow.Shared.Kernel.Identity.Authorization;

namespace Wallow.Identity.Tests.Features.ApiKeys.CreateApiKey;

public sealed class ApiKeyCreationPolicyTests
{
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(9, 10, true)]
    [InlineData(10, 10, false)]
    [InlineData(11, 10, false)]
    public void QuotaRequiresAnAvailableSlot(int active, int limit, bool allowed)
    {
        ApiKeyCreationPolicy.CheckQuota(active, limit).Should().Be(new ApiKeyQuotaDecision(allowed, limit));
    }

    [Fact]
    public void ScopeDecisionsPreserveInputOrderAndUseOnlyTheCallerAndCatalogFacts()
    {
        string[] requested = ["unknown", "storage.read", "storage.write", "missing"];
        HashSet<string> known = ["storage.read", "storage.write"];
        HashSet<string> permissions = [PermissionType.StorageRead];

        ApiKeyCreationPolicy.UnknownScopes(requested, known).Should().Equal("unknown", "missing");
        ApiKeyCreationPolicy.FirstDeniedScope(["storage.read", "storage.write"], permissions).Should().Be("storage.write");
        ApiKeyCreationPolicy.FirstDeniedScope(["storage.read"], permissions).Should().BeNull();
    }
}
