using System.Reflection;
using NetArchTest.Rules;

#pragma warning disable CA1024 // Keep callable MemberData factories.

namespace Wallow.Architecture.Tests;

public class ModuleIsolationTests
{
    public static IEnumerable<object[]> GetModuleLayerCombinations()
    {
        foreach (string moduleName in TestConstants.AllModules)
        {
            foreach (string layer in ModuleLayout.Layers(moduleName))
            {
                yield return [moduleName, layer];
            }
        }
    }

    [Theory]
    [MemberData(nameof(GetModuleLayerCombinations))]
    public void ModuleLayer_ShouldNotReference_AnyOtherModule(string sourceModule, string sourceLayer)
    {
        Assembly sourceAssembly = ModuleLayout.Load(sourceModule, sourceLayer);
        Types types = Types.InAssembly(sourceAssembly);

        foreach (string targetModule in TestConstants.AllModules)
        {
            if (targetModule == sourceModule)
            {
                continue;
            }

            TestResult result = types
                .ShouldNot()
                .HaveDependencyOn($"Wallow.{targetModule}")
                .GetResult();

            result.IsSuccessful.Should().BeTrue(
                $"{sourceModule}.{sourceLayer} should not reference {targetModule}. " +
                $"Modules must communicate only via Shared.Contracts events. " +
                $"Failing types: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
        }
    }
}
