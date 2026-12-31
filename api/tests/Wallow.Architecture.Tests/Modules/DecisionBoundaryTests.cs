using System.Reflection;
using Mono.Cecil;
using NetArchTest.Rules;
using Wallow.Identity.Infrastructure.Services;

namespace Wallow.Architecture.Tests.Modules;

public sealed class DecisionBoundaryTests
{
    [Fact]
    public void EveryDomainIncludingFeatureLocalPoliciesKeepsDecisionsFreeOfIo()
    {
        foreach (string module in TestConstants.AllModules)
        {
            DomainViolations(ModuleLayout.Load(module, "Domain"), $"Wallow.{module}.Domain")
                .Should().BeEmpty($"load facts and apply effects outside the {module} domain");
        }
    }

    [Fact]
    public void DecisionsAreIdentifiedByNamespaceAndAnEmptyScanFails()
    {
        Assembly assembly = typeof(DecisionBoundaryTests).Assembly;
        DomainViolations(assembly, "Wallow.Architecture.Tests.Modules.Fixtures.Domain")
            .Select(name => name.Split('.').Last()).Should().BeEquivalentTo([
                "DatabaseDecision", "MessageDecision", "HttpDecision", "HttpClientDecision", "DatabaseRead"
            ]);
        Assert.Throws<InvalidOperationException>(() => DomainViolations(assembly, "Wallow.Missing.Domain"));

        // This existing coordinator loads facts from repositories and is deliberately outside the domain.
        DomainTypes(typeof(ClientAccessPolicy).Assembly, "Wallow.Identity.Domain").GetTypes()
            .Should().NotContain(typeof(ClientAccessPolicy));
    }

    private static PredicateList DomainTypes(Assembly assembly, string domain) =>
        Types.InAssembly(assembly).That().ResideInNamespaceStartingWith(domain);

    private static IEnumerable<string> DomainViolations(Assembly assembly, string domain)
    {
        PredicateList types = DomainTypes(assembly, domain);
        if (!types.GetTypes().Any())
        {
            throw new InvalidOperationException($"No decisions or domain entities found in {domain}.");
        }

        return types.ShouldNot().HaveDependencyOnAny(
            "Microsoft.EntityFrameworkCore", "Wolverine", "Microsoft.AspNetCore.Http",
            "Microsoft.AspNetCore.Mvc", "System.Net.Http").GetResult().FailingTypeNames ?? [];
    }

    [Fact]
    public void HttpActionsLeaveEntityFrameworkToTheirQueryOrWorkflowOwner()
    {
        // Identity owns this one call until 5.1.1 extracts the role catalog query.
        // Exact multiset equality rejects additional calls and expired exceptions.
        string[] exceptions =
        [
            "Wallow.Identity.Api.Controllers.RolesController.GetRoles(System.Threading.CancellationToken) -> " +
            "Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync"
        ];
        TestConstants.AllModules.SelectMany(module =>
            EfReferences(ModuleLayout.Load(module, "Api"), $"Wallow.{module}.Api."))
            .Should().BeEquivalentTo(exceptions, "move direct EF use out of HTTP and remove resolved exceptions");
    }

    [Fact]
    public void TheHttpCheckSeesAsyncCallsAndConstructorInjection()
    {
        string[] references = EfReferences(typeof(DecisionBoundaryTests).Assembly,
            "Wallow.Architecture.Tests.Modules.Fixtures.Domain.").ToArray();
        references.Should().ContainSingle(entry => entry.EndsWith(
            ".Read(System.Linq.IQueryable`1<System.String>,System.Threading.CancellationToken) -> Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync",
            StringComparison.Ordinal));
        references.Should().Contain(entry => entry.Contains(".ctor(Microsoft.EntityFrameworkCore.DbContext)", StringComparison.Ordinal));
    }

    private static IEnumerable<string> EfReferences(Assembly runtime, string prefix)
    {
        using AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(runtime.Location);
        TypeDefinition[] types = assembly.MainModule.GetTypes()
            .Where(type => type.FullName.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        types.Should().NotBeEmpty(prefix);

        // Map generated MoveNext calls back to the precise overload that owns them.
        Dictionary<TypeDefinition, MethodDefinition> stateMachines = types.SelectMany(type => type.Methods)
            .SelectMany(method => method.CustomAttributes
                .Where(attribute => attribute.AttributeType.FullName == "System.Runtime.CompilerServices.AsyncStateMachineAttribute")
                .Select(attribute => (State: (TypeDefinition)attribute.ConstructorArguments[0].Value, Method: method)))
            .ToDictionary(pair => pair.State, pair => pair.Method);

        foreach (TypeDefinition type in types)
        {
            foreach (MemberReference member in type.Fields.Cast<MemberReference>().Concat(type.Methods).Where(UsesEf))
            {
                yield return member.FullName;
            }

            foreach (MethodDefinition method in type.Methods.Where(method => method.HasBody))
            {
                MethodDefinition caller = stateMachines.GetValueOrDefault(type, method);
                foreach (MemberReference reference in method.Body.Instructions
                    .Select(instruction => instruction.Operand).OfType<MemberReference>().Where(UsesEf))
                {
                    string signature = string.Join(',', caller.Parameters.Select(parameter => parameter.ParameterType.FullName));
                    yield return $"{caller.DeclaringType.FullName}.{caller.Name}({signature}) -> {reference.DeclaringType?.FullName}.{reference.Name}";
                }
            }
        }

        static bool UsesEf(MemberReference reference) =>
            reference.FullName.Contains("Microsoft.EntityFrameworkCore.", StringComparison.Ordinal);
    }
}
