using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Domain.Policies.OrganizationClientsRegister;
using Wallow.Shared.Kernel.Configuration;

namespace Wallow.Identity.Tests.Features.OrganizationClients.OrganizationClientsRegister;

public sealed class ClientRegistrationNamesTests
{
    [Theory]
    [InlineData("Client", "  ThE PlaTForm  ", true)]
    [InlineData("The Platform", " ", true)]
    [InlineData("The Platform", "Client", false)]
    [InlineData("Client", null, false)]
    public void OnlyTheEffectiveApplicationDisplayNameIsReserved(string name, string? display, bool reserved)
    {
        ClientRegistrationNames result = ClientRegistrationNames.Evaluate(
            RegisteredClientKind.Application, name, display, "  tagline ", new() { AppName = "The Platform" });
        result.Reserved.Should().Be(reserved);
        result.Tagline.Should().Be("tagline");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void ApplicationLengthChecksUseTrimmedValues(int extra, bool tooLong)
    {
        string name = " " + new string('x', 200 + extra) + " ";
        ClientRegistrationNames result = ClientRegistrationNames.Evaluate(
            RegisteredClientKind.Application, name, name, new string('y', 500 + extra), new());
        result.LongName.Should().Be(tooLong);
        result.LongDisplayName.Should().Be(tooLong);
        result.LongTagline.Should().Be(tooLong);
    }

    [Fact]
    public void ServiceAccountsStillNeedANameButIgnoreApplicationBranding()
    {
        ClientRegistrationNames result = ClientRegistrationNames.Evaluate(RegisteredClientKind.ServiceAccount,
            "  ", "The Platform", new string('x', 501), new() { AppName = "The Platform" });
        result.MissingName.Should().BeTrue();
        result.Reserved.Should().BeFalse();
        result.DisplayName.Should().BeNull();
        result.Tagline.Should().BeNull();
    }
}
