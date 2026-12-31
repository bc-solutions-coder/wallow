using Wallow.Identity.Domain.Policies.ExternalLoginCallback;

namespace Wallow.Identity.Tests.Features.Account.ExternalLoginCallback;

public sealed class ExternalSignInPolicyTests
{
    [Theory]
    [InlineData(true, false, false, true, true)]
    [InlineData(true, true, false, false, false)]
    [InlineData(false, false, false, false, false)]
    [InlineData(false, false, true, true, false)]
    [InlineData(false, false, true, false, true)]
    public void ExistingAccountsKeepTheirEnrollmentOrExemption(
        bool enrolled, bool exempt, bool required, bool grace, bool expected) =>
        ExternalSignInPolicy.RequiresChallenge(enrolled, exempt, required, grace).Should().Be(expected);
}
