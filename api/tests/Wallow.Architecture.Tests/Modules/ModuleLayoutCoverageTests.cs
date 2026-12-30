using System.Reflection;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc;
using Wallow.Modules.Registry;
using Wallow.Shared.Infrastructure.Modules;

namespace Wallow.Architecture.Tests.Modules;

public sealed class ModuleLayoutCoverageTests
{
    [Fact]
    public void EveryModuleProjectMustHaveAnOwnerAndACompiledAssembly()
    {
        DirectoryInfo? api = new(AppContext.BaseDirectory);
        while (api is not null && !File.Exists(Path.Combine(api.FullName, "Wallow.slnx")))
        {
            api = api.Parent;
        }

        string root = Path.Combine(api!.FullName, "src", "Modules");
        string[] projects = Directory.GetFiles(root, "*.csproj", SearchOption.AllDirectories);
        string[] expected = WallowModuleRegistry.All.SelectMany(module =>
            ModuleLayout.Layers(module.Name).Select(layer =>
                ModuleLayout.Load(module.Name, layer).GetName().Name!)).ToArray();

        string[] runtimeProjects = projects.Where(path => !path.EndsWith(".Contracts.csproj", StringComparison.Ordinal))
            .Select(path => Path.GetFileNameWithoutExtension(path)).ToArray();
        runtimeProjects.Should().BeEquivalentTo(expected, "registry and on-disk runtimes must agree in both directions");

        foreach (string project in projects)
        {
            string name = Path.GetFileNameWithoutExtension(project);
            string owner = Directory.GetParent(project)!.Parent!.Name;
            TestConstants.AllModules.Should().Contain(owner);
            Assembly assembly = Assembly.Load(name);
            string[] references = XDocument.Load(project).Descendants("ProjectReference")
                .Select(node => Path.GetFileNameWithoutExtension(node.Attribute("Include")!.Value.Replace('\\', '/')))
                .Concat(assembly.GetReferencedAssemblies().Select(reference => reference.Name!))
                .Distinct().ToArray();

            foreach (string reference in references.Where(expected.Contains))
            {
                IsPrivateReferenceAllowed(owner, name, reference).Should().BeTrue(
                    $"{name} references private runtime {reference}. Use its public contract.");
            }
        }
    }

    [Theory]
    [InlineData("Wallow.Storage", "Wallow.Inquiries", false)]
    [InlineData("Wallow.Storage", "Wallow.Identity.Application", false)]
    [InlineData("Wallow.Storage.Contracts", "Wallow.Storage", false)]
    [InlineData("Wallow.Storage.Api", "Wallow.Storage.Application", true)]
    public void RejectsForeignRuntimeAndContractBackReferences(string source, string target, bool allowed) =>
        IsPrivateReferenceAllowed("Storage", source, target).Should().Be(allowed);

    [Fact]
    public void EveryModuleRetainsItsDomainHttpAndHandlerCoverage()
    {
        foreach (IWallowModule module in WallowModuleRegistry.All)
        {
            string name = module.Name;
            Type[] domain = ModuleLayout.Load(name, "Domain").GetTypes();
            domain.Should().Contain(type => type.Namespace != null &&
                type.Namespace.StartsWith($"Wallow.{name}.Domain.", StringComparison.Ordinal));
            ModuleLayout.Load(name, "Api").GetTypes().Should().Contain(type => type.IsSubclassOf(typeof(ControllerBase)));
            module.HandlerAssemblies.Should().NotBeEmpty().And.OnlyHaveUniqueItems();
            if (ModuleLayout.IsConsolidated(name))
            {
                module.HandlerAssemblies.Should().Equal(module.GetType().Assembly);
            }
        }
    }

    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore")]
    [InlineData("Microsoft.AspNetCore.Mvc")]
    public void DomainDependencyScanRejectsFrameworkTypes(string dependency)
    {
        NetArchTest.Rules.TestResult result = NetArchTest.Rules.Types.InAssembly(typeof(ForbiddenDependencies).Assembly)
            .That().HaveName(nameof(ForbiddenDependencies)).ShouldNot().HaveDependencyOn(dependency).GetResult();
        result.FailingTypeNames.Should().ContainSingle().Which.Should().EndWith(nameof(ForbiddenDependencies));
    }

    private static bool IsPrivateReferenceAllowed(string owner, string source, string target) =>
        !source.EndsWith(".Contracts", StringComparison.Ordinal) &&
        target.StartsWith($"Wallow.{owner}.", StringComparison.Ordinal);
}

internal sealed record ForbiddenDependencies(Microsoft.EntityFrameworkCore.DbContext Context, ControllerBase Controller);
