using System.Reflection;
using NetArchTest.Rules;
using OpenIddict.Abstractions;

namespace Wallow.Architecture.Tests;

public sealed class BrandingIdentitySeamTests
{
    [Fact]
    public void BrandingMustResolveClientOwnershipThroughTheDirectoryContract()
    {
        Assembly assembly = ModuleLayout.Load("Branding", "Runtime");
        TestResult result = CheckOwnership(assembly);

        result.IsSuccessful.Should().BeTrue(
            "Branding must use IOrganizationClientDirectory for client ownership. " +
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Fact]
    public void DirectOpenIddictAccessIsDetected()
    {
        TestResult result = CheckOwnership(typeof(DirectClientLookup).Assembly);
        result.IsSuccessful.Should().BeFalse();
        result.FailingTypeNames.Should().Contain(name => name.EndsWith(nameof(DirectClientLookup), StringComparison.Ordinal));
    }

    private static TestResult CheckOwnership(Assembly assembly) =>
        Types.InAssembly(assembly).ShouldNot().HaveDependencyOn("OpenIddict").GetResult();

    private sealed record DirectClientLookup(IOpenIddictApplicationManager Manager);
}
