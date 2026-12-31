using Wallow.Identity.Domain.Policies.ExternalLoginCallback;

namespace Wallow.Identity.Tests.Features.Account.ExternalLoginCallback;

public sealed class ExternalSignInPolicyTests
{
    [Fact]
    public void EnrolledAccountsRequireAChallengeUnlessExempt()
    {
        ExternalSignInPolicy.Decide(true, false, false, true).Should().Be(ExternalSignInStep.Challenge);
        ExternalSignInPolicy.Decide(true, true, false, false).Should().Be(ExternalSignInStep.SignIn);
    }

    [Fact]
    public void UnenrolledAccountsNeedEnrollmentOnlyWhenRequiredAndOutsideGrace()
    {
        ExternalSignInPolicy.Decide(false, false, false, false).Should().Be(ExternalSignInStep.SignIn);
        ExternalSignInPolicy.Decide(false, false, true, true).Should().Be(ExternalSignInStep.SignIn);
        ExternalSignInPolicy.Decide(false, false, true, false).Should().Be(ExternalSignInStep.Enroll);
    }
}
