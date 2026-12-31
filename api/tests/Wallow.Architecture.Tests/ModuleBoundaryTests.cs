using System.Reflection;
using NetArchTest.Rules;

#pragma warning disable CA1024 // Keep callable MemberData factories.
#pragma warning disable CA1310 // These checks inspect CLR type names.

namespace Wallow.Architecture.Tests;

public class ModuleBoundaryTests
{
    public static IEnumerable<object[]> GetModuleNames()
    {
        foreach (string moduleName in TestConstants.AllModules)
        {
            yield return [moduleName];
        }
    }

    [Theory]
    [MemberData(nameof(GetModuleNames))]
    public void DomainNamespace_ShouldNotHaveForbiddenDependencies(string moduleName)
    {
        Assembly domainAssembly = ModuleLayout.Load(moduleName, "Domain");

        string[] forbiddenDependencies =
        [
            $"Wallow.{moduleName}.Application",
            $"Wallow.{moduleName}.Infrastructure",
            $"Wallow.{moduleName}.Api",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Dapper",
            "Marten",
            "RabbitMQ.Client",
            "Wolverine",
            "Wallow.Shared.Contracts",
            $"Wallow.{moduleName}.Messaging",
            "FluentValidation"
        ];

        foreach (string dependency in forbiddenDependencies)
        {
            TestResult result = Types.InAssembly(domainAssembly)
                .That().ResideInNamespaceStartingWith($"Wallow.{moduleName}.Domain")
                .ShouldNot()
                .HaveDependencyOn(dependency)
                .GetResult();

            IEnumerable<string> offenders = result.FailingTypeNames ?? [];
            if (moduleName == "Identity" && dependency == "Microsoft.AspNetCore")
            {
                // Only these two entities inherit ASP.NET Core Identity base types.
                offenders = offenders.Except(["Wallow.Identity.Domain.Entities.WallowRole", "Wallow.Identity.Domain.Entities.WallowUser"]);
                Types.InAssembly(domainAssembly).That().ResideInNamespaceStartingWith("Wallow.Identity.Domain")
                    .ShouldNot().HaveDependencyOn("Microsoft.AspNetCore.Mvc").GetResult().IsSuccessful
                    .Should().BeTrue("even the user and role entities must stay independent of MVC");
            }

            offenders.Should().BeEmpty($"the {moduleName} domain must not depend on {dependency}");
        }
    }

    [Theory]
    [MemberData(nameof(GetModuleNames))]
    public void ApplicationNamespace_ShouldNotHaveForbiddenDependencies(string moduleName)
    {
        Assembly applicationAssembly = ModuleLayout.Load(moduleName, "Application");

        List<string> forbiddenDependencies =
        [
            $"Wallow.{moduleName}.Infrastructure",
            $"Wallow.{moduleName}.Api",
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Dapper",
            "RabbitMQ.Client"
        ];

        // Consolidated features can query their own context. Cross-module references
        // remain forbidden, as do infrastructure dependencies in domain and HTTP types.
        if (ModuleLayout.IsConsolidated(moduleName))
        {
            forbiddenDependencies.Remove($"Wallow.{moduleName}.Infrastructure");
            forbiddenDependencies.Remove("Microsoft.EntityFrameworkCore");
        }

        // Event-sourced modules may use Marten in the Application namespace.
        if (!TestConstants.EventSourcedModules.Contains(moduleName))
        {
            forbiddenDependencies.Add("Marten");
        }

        foreach (string dependency in forbiddenDependencies)
        {
            TestResult result = Types.InAssembly(applicationAssembly)
                .That().ResideInNamespaceStartingWith($"Wallow.{moduleName}.Application")
                .ShouldNot()
                .HaveDependencyOn(dependency)
                .GetResult();

            result.IsSuccessful.Should().BeTrue(
                $"Wallow.{moduleName}.Application should not depend on {dependency}. " +
                $"Failing types: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
        }
    }

    [Theory]
    [MemberData(nameof(GetModuleNames))]
    public void ApiNamespace_ShouldNotDependOn_InfrastructureNamespace(string moduleName)
    {
        Assembly apiAssembly = ModuleLayout.Load(moduleName, "Api");

        TestResult result = Types.InAssembly(apiAssembly)
            .That().ResideInNamespaceStartingWith($"Wallow.{moduleName}.Api")
            .ShouldNot()
            .HaveDependencyOn($"Wallow.{moduleName}.Infrastructure")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            $"Wallow.{moduleName}.Api should not depend on Wallow.{moduleName}.Infrastructure. " +
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Theory]
    [MemberData(nameof(GetModuleNames))]
    public void DomainEntities_ShouldBeSealed(string moduleName)
    {
        Assembly domainAssembly = ModuleLayout.Load(moduleName, "Domain");

        TestResult result = Types.InAssembly(domainAssembly)
            .That()
            .ResideInNamespace($"Wallow.{moduleName}.Domain.Entities")
            .Should()
            .BeSealed()
            .GetResult();

        // WallowUser and WallowRole are exempt from this sealing convention.
        if (moduleName == "Identity")
        {
            string[]? failures = result.FailingTypeNames?
                .Where(t => !t.Contains("WallowUser", StringComparison.Ordinal) && !t.Contains("WallowRole", StringComparison.Ordinal))
                .ToArray();
            failures.Should().BeNullOrEmpty(
                $"Domain entities in {moduleName} module should be sealed (excluding ASP.NET Identity types). " +
                $"Failing types: {string.Join(", ", failures ?? [])}");
            return;
        }

        result.IsSuccessful.Should().BeTrue(
            $"Domain entities in {moduleName} module should be sealed to prevent inheritance. " +
            $"Failing types: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Theory]
    [MemberData(nameof(GetModuleNames))]
    public void CommandsAndQueries_ShouldBeSealed(string moduleName)
    {
        Assembly applicationAssembly = ModuleLayout.Load(moduleName, "Application");

        TestResult commandResult = Types.InAssembly(applicationAssembly)
            .That()
            .HaveNameEndingWith("Command")
            .Should()
            .BeSealed()
            .GetResult();

        commandResult.IsSuccessful.Should().BeTrue(
            $"Commands in {moduleName} module should be sealed. " +
            $"Failing types: {string.Join(", ", commandResult.FailingTypeNames ?? Array.Empty<string>())}");

        TestResult queryResult = Types.InAssembly(applicationAssembly)
            .That()
            .HaveNameEndingWith("Query")
            .And()
            .ResideInNamespaceStartingWith($"Wallow.{moduleName}.Application.Queries")
            .Should()
            .BeSealed()
            .GetResult();

        queryResult.IsSuccessful.Should().BeTrue(
            $"Queries in {moduleName} module should be sealed. " +
            $"Failing types: {string.Join(", ", queryResult.FailingTypeNames ?? Array.Empty<string>())}");
    }
}
