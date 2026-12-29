using Microsoft.Extensions.Options;
using Wallow.Identity.Infrastructure.Options;

namespace Wallow.Identity.Tests.Infrastructure;

public class InvalidClientLockoutOptionsTests
{
    [Fact]
    public void SectionName_IsIdentityInvalidClientLockout()
    {
        InvalidClientLockoutOptions.SectionName.Should().Be("Identity:InvalidClientLockout");
    }

    [Fact]
    public void Defaults_FiveFailuresInFiveMinutes_LockForFiveMinutes()
    {
        InvalidClientLockoutOptions options = new();

        options.FailureThreshold.Should().Be(5);
        options.WindowMinutes.Should().Be(5);
        options.LockoutMinutes.Should().Be(5);
        new InvalidClientLockoutOptionsValidator().Validate(null, options).Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 5, 5, "FailureThreshold")]
    [InlineData(5, -1, 5, "WindowMinutes")]
    [InlineData(5, 5, 0, "LockoutMinutes")]
    public void Validate_RejectsNonPositiveSettings(int threshold, int window, int duration, string setting)
    {
        InvalidClientLockoutOptions options = new()
        {
            FailureThreshold = threshold,
            WindowMinutes = window,
            LockoutMinutes = duration,
        };

        ValidateOptionsResult result = new InvalidClientLockoutOptionsValidator().Validate(null, options);

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain($"Identity:InvalidClientLockout:{setting}");
    }
}
