using System.Reflection;
using System.Xml.Linq;

namespace Wallow.Architecture.Tests.Modules;

public sealed class SharedProjectBoundaryTests
{
    [Fact]
    public void SharedProjectsNeverDependOnModulesOrHosts()
    {
        string root = Path.Combine(FeatureStructureTests.ModulesDirectory(), "..", "Shared");
        Violations(root, name => Assembly.Load(name).GetReferencedAssemblies().Select(reference => reference.Name!))
            .Should().BeEmpty("move module-specific work out of Shared and into its owner");
    }

    [Fact]
    public void NewProjectsAreCheckedForSourceAndCompiledBackReferences()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "Wallow.Shared.Core.csproj"), "<Project />");
            Violations(root.FullName, _ => []).Should().BeEmpty();

            string project = Path.Combine(root.CreateSubdirectory("Nested").FullName, "Wallow.Shared.New.csproj");
            File.WriteAllText(project, """
                <Project>
                  <ItemGroup>
                    <ProjectReference Include="..\Wallow.Shared.Core.csproj" />
                    <ProjectReference Include="..\..\Modules\Wallow.Storage.csproj" />
                    <ProjectReference Include="../../Wallow.Api/Wallow.Api.csproj" />
                  </ItemGroup>
                </Project>
                """);

            Violations(root.FullName, name => name == "Wallow.Shared.New"
                ? ["Wallow.Shared.Core", "Wallow.Inquiries.Contracts", "Wallow.AppHost", "System.Runtime"]
                : []).Should().BeEquivalentTo([
                    "Wallow.Shared.New references project Wallow.Storage.csproj",
                    "Wallow.Shared.New references project Wallow.Api.csproj",
                    "Wallow.Shared.New references assembly Wallow.Inquiries.Contracts",
                    "Wallow.Shared.New references assembly Wallow.AppHost"
                ]);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("Wallow.Shared.Kernel", "vendor/finbuckle/src/Finbuckle.MultiTenant.AspNetCore/Finbuckle.MultiTenant.AspNetCore.csproj", false)]
    [InlineData("Wallow.Shared.Infrastructure.Core", "other/Finbuckle.MultiTenant.AspNetCore.csproj", false)]
    [InlineData("Wallow.Shared.Infrastructure.Core", "vendor/finbuckle/src/Finbuckle.MultiTenant.AspNetCore/Finbuckle.MultiTenant.AspNetCore.csproj", true)]
    public void OnlyInfrastructureCanUseThePinnedProviders(string project, string relative, bool expected)
    {
        string api = Path.GetTempPath();
        string root = Path.Combine(api, "src", "Shared");
        IsPinnedProvider(root, Path.Combine(root, project, project + ".csproj"), Path.Combine(api, relative))
            .Should().Be(expected);
    }

    private static bool IsPinnedProvider(string root, string project, string target)
    {
        const string adapter = "Wallow.Shared.Infrastructure.Core";
        string name = Path.GetFileNameWithoutExtension(target);
        return name is "Finbuckle.MultiTenant.AspNetCore" or "Finbuckle.MultiTenant.EntityFrameworkCore"
               && Path.GetFullPath(project) == Path.GetFullPath(Path.Combine(root, adapter, adapter + ".csproj"))
               && Path.GetFullPath(target) == Path.GetFullPath(Path.Combine(root, "..", "..", "vendor", "finbuckle", "src", name, name + ".csproj"));
    }

    private static IEnumerable<string> Violations(string root, Func<string, IEnumerable<string>> assemblyReferences)
    {
        Dictionary<string, string> projects = Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetFullPath(path), path =>
                XDocument.Load(path).Descendants("AssemblyName").FirstOrDefault()?.Value ??
                Path.GetFileNameWithoutExtension(path), StringComparer.Ordinal);
        projects.Should().NotBeEmpty();

        foreach ((string path, string name) in projects)
        {
            foreach (XElement reference in XDocument.Load(path).Descendants("ProjectReference"))
            {
                string include = reference.Attribute("Include")!.Value.Replace('\\', '/');
                string target = Path.GetFullPath(include, Path.GetDirectoryName(path)!);
                if (!projects.ContainsKey(target) && !IsPinnedProvider(root, path, target))
                {
                    yield return $"{name} references project {Path.GetFileName(target)}";
                }
            }

            foreach (string reference in assemblyReferences(name))
            {
                if (reference.StartsWith("Wallow.", StringComparison.Ordinal) && !projects.ContainsValue(reference))
                {
                    yield return $"{name} references assembly {reference}";
                }
            }
        }
    }
}
