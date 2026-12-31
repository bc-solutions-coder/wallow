using System.Reflection;
using Wallow.Modules.Registry;
using Wallow.Shared.Infrastructure.Modules;

namespace Wallow.Architecture.Tests;

/// <summary>
/// The registered entry point determines the runtime layout. A missing layer must
/// fail discovery even when an older build left a matching assembly on disk.
/// </summary>
internal static class ModuleLayout
{
    public static bool IsConsolidated(string moduleName) =>
        Find(moduleName).GetType().Assembly.GetName().Name == $"Wallow.{moduleName}";

    public static Assembly Load(string moduleName, string layer) =>
        IsConsolidated(moduleName)
            ? Find(moduleName).GetType().Assembly
            : Assembly.Load($"Wallow.{moduleName}.{layer}");

    public static IEnumerable<string> Layers(string moduleName) =>
        IsConsolidated(moduleName) ? ["Runtime"] : ["Domain", "Application", "Infrastructure", "Api"];

    private static IWallowModule Find(string moduleName) =>
        WallowModuleRegistry.All.Single(module => module.Name == moduleName);
}
