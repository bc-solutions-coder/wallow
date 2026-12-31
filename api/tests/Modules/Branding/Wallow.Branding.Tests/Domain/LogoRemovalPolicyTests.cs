using Wallow.Branding.Domain;

namespace Wallow.Branding.Tests.Domain;

public sealed class LogoRemovalPolicyTests
{
    [Theory]
    [InlineData("winner", "winner", null)]
    [InlineData("other", "winner", "other")]
    [InlineData("other", null, "other")]
    [InlineData(null, "winner", null)]
    public void CommitOnlyRemovesTheDisplacedKey(string? displaced, string? current, string? expected)
    {
        LogoRemovalPolicy.AfterCommit(displaced, current).Should().Be(expected);
    }

    [Theory]
    [InlineData(false, "old", "new", null, "")]
    [InlineData(true, "old", "new", "new", "old")]
    [InlineData(true, "old", "new", "old", "new")]
    [InlineData(true, "old", "new", "other", "new,old")]
    [InlineData(true, "old", "new", null, "new,old")]
    [InlineData(true, "old", null, "old", "")]
    [InlineData(true, "old", null, null, "old")]
    [InlineData(true, "same", "same", null, "same")]
    [InlineData(true, null, "new", "new", "")]
    public void RecoveryProtectsTheCurrentKeyOrBothIfUnknown(
        bool confirmed, string? previous, string? candidate, string? current, string expected)
    {
        LogoRemovalPolicy.AfterFailure(previous, candidate, confirmed, current)
            .Should().Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries));
    }
}
