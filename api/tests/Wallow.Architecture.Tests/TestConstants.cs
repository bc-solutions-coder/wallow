using Wallow.Modules.Registry;

namespace Wallow.Architecture.Tests;

internal static class TestConstants
{
    public static readonly string[] AllModules =
        WallowModuleRegistry.All.Select(module => module.Name).Order().ToArray();

    public static readonly string[] EventSourcedModules =
    [
    ];
}
