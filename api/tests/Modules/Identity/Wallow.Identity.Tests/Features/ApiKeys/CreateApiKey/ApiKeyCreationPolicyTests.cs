using Wallow.Identity.Domain.Policies.CreateApiKey;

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
}
