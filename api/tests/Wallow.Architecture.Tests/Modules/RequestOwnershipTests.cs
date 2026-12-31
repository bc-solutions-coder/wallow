using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Wallow.Architecture.Tests.Modules;

public sealed class RequestOwnershipTests
{
    // Include the reference facades used by MVC and LINQ so a direct Select(...).ToList()
    // projection binds to the real methods even in this intentionally partial compilation.
    private static readonly MetadataReference[] _references =
    [
        MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
        MetadataReference.CreateFromFile(Assembly.Load("System.Runtime").Location),
        MetadataReference.CreateFromFile(Assembly.Load("System.Collections").Location),
        MetadataReference.CreateFromFile(Assembly.Load("Wallow.Shared.Kernel").Location),
        MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(ControllerBase).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(IActionResult).Assembly.Location)
    ];

    [Fact]
    public void RejectDirectDuplicateReadsAndReportUncertainOwners()
    {
        List<string> duplicates = [];
        foreach (string module in TestConstants.AllModules)
        {
            string root = Path.Combine(FeatureStructureTests.ModulesDirectory(), module, $"Wallow.{module}");
            string features = Path.Combine(root, "Features");
            string[] files = Directory.GetFiles(features, "*.cs", SearchOption.AllDirectories);
            files.Should().Contain(file => file.Contains("Controller.", StringComparison.Ordinal));

            // Include the other half of each partial controller to resolve injected repositories.
            IEnumerable<SyntaxTree> sources = files.Concat(Directory.GetFiles(root, "*Controller.cs"))
                .Select(file => Parse(File.ReadAllText(file), path:
                    $"api/src/Modules/{module}/Wallow.{module}/{Path.GetRelativePath(root, file).Replace('\\', '/')}"));
            SyntaxTree imports = Parse("""
                global using System;
                global using System.Collections.Generic;
                global using System.Linq;
                global using System.Threading;
                global using System.Threading.Tasks;
                """, "GlobalUsings.cs");
            CSharpCompilation compilation = CSharpCompilation.Create("Ownership", sources.Append(imports),
                [.. _references, MetadataReference.CreateFromFile(ModuleLayout.Load(module, "Api").Location)]);

            foreach (Finding finding in Findings(compilation))
            {
                if (finding.Confirmed)
                {
                    duplicates.Add(finding.Message);
                }
                else
                {
                    TestContext.Current.AddWarning(finding.Message);
                }
            }
        }

        duplicates.Should().BeEmpty("a direct HTTP read and its skipped local request must have one owner");
    }

    [Theory]
    [InlineData("return catalog.Read(page);", "Consolidate")]
    [InlineData("return new[] { catalog.Read(page) }.Select(value => value).ToList()[0];", "Consolidate")]
    [InlineData("return bus.InvokeAsync(shared);", null)]
    [InlineData("return bus.InvokeAsync(new LocalQuery());", null)]
    [InlineData("var query = new LocalQuery(); catalog.Read(page); return bus.InvokeAsync(query);", null)]
    [InlineData("bus.InvokeAsync(unknown); return catalog.Read(page);", "Investigate")]
    [InlineData("return other.Read();", null)]
    [InlineData("return catalog.Read();", "Investigate")]
    [InlineData("return catalog.Read(1);", "Investigate")]
    [InlineData("Notify(); return catalog.Read(page);", "Investigate")]
    [InlineData("unknown.Send(new LocalQuery()); return catalog.Read(page);", "Investigate")]
    public void OnlyARepeatedRepositoryCallWithAnUnusedLocalRequestIsReported(string body, string? expected)
    {
        CSharpCompilation compilation = CSharpCompilation.Create("Fixture", [
            Parse("""
                interface ICatalogRepository { int Read(); int Read(int page); }
                interface IOtherRepository { int Read(); }
                interface IBus { int InvokeAsync(object message); }
                class SharedQuery;
                partial class ItemsController(ICatalogRepository catalog, IOtherRepository other, IBus bus);
                """, path: "ItemsController.cs"),
            Parse($$"""
                using System.Linq;
                partial class ItemsController
                {
                    public int List(SharedQuery shared, dynamic unknown, int page) { {{body}} }
                    private static void Notify() { }
                }
                """, path: "List/ItemsController.List.cs"),
            Parse("""
                class LocalQuery { public int Page { get; set; } }
                class LocalHandler(ICatalogRepository source) { public int Handle(LocalQuery query) => source.Read(query.Page); }
                """, path: "List/LocalHandler.cs"),
            Parse("""
                class ListTests(IBus bus) { void Test() => bus.InvokeAsync(new LocalQuery()); }
                """, path: "List/ListTests.cs")
        ], _references);

        if (expected == null)
        {
            Findings(compilation).Should().BeEmpty();
            return;
        }

        Finding finding = Findings(compilation).Should().ContainSingle().Which;
        finding.Confirmed.Should().Be(expected == "Consolidate");
        finding.Message.Should().StartWith(expected).And.Contain("ItemsController.List")
            .And.Contain("List/ItemsController.List.cs").And.Contain("List/LocalHandler.cs")
            .And.Contain("ICatalogRepository.Read").And.Contain("LocalQuery");
    }

    [Fact]
    public void DirectServiceReadsWithoutARequestAreValid()
    {
        CSharpCompilation compilation = CSharpCompilation.Create("Fixture", [
            Parse("""
                interface IReader { int Read(); }
                class ItemsController(IReader reader) { public int List() => reader.Read(); }
                """, path: "List/ItemsController.List.cs")
        ]);
        Findings(compilation).Should().BeEmpty();
    }

    private static SyntaxTree Parse(string source, string path) =>
        CSharpSyntaxTree.ParseText(source, path: path, cancellationToken: TestContext.Current.CancellationToken);

    private sealed record Finding(bool Confirmed, string Message);
    private sealed record RepositoryCall(string Name, IMethodSymbol? Target, ArgumentListSyntax Arguments);

    private static IEnumerable<Finding> Findings(CSharpCompilation compilation)
    {
        foreach (IGrouping<string?, SyntaxTree> feature in compilation.SyntaxTrees.GroupBy(file => Path.GetDirectoryName(file.FilePath)))
        {
            MethodDeclarationSyntax[] methods = feature.SelectMany(file => file.GetRoot().DescendantNodes())
                .OfType<MethodDeclarationSyntax>().ToArray();
            foreach (MethodDeclarationSyntax handler in methods.Where(method => method.Identifier.ValueText is "Handle" or "HandleAsync"))
            {
                SemanticModel model = compilation.GetSemanticModel(handler.SyntaxTree);
                ITypeSymbol? request = model.GetDeclaredSymbol(handler)?.Parameters.FirstOrDefault()?.Type;
                if (request == null || !request.Locations.Any(location => feature.Contains(location.SourceTree))
                    || !(request.Name.EndsWith("Query", StringComparison.Ordinal) || request.Name.EndsWith("Command", StringComparison.Ordinal)))
                {
                    continue;
                }

                RepositoryCall[] local = RepositoryCalls(handler, model).ToArray();
                if (local.Length == 0)
                {
                    continue;
                }

                foreach (MethodDeclarationSyntax action in methods.Where(method =>
                    method.Modifiers.Any(SyntaxKind.PublicKeyword) && method.Parent is ClassDeclarationSyntax type
                    && type.Identifier.ValueText.EndsWith("Controller", StringComparison.Ordinal)))
                {
                    SemanticModel controller = compilation.GetSemanticModel(action.SyntaxTree);
                    RepositoryCall[] matches = RepositoryCalls(action, controller)
                        .Where(call => local.Any(candidate => candidate.Name == call.Name)).ToArray();
                    if (matches.Length == 0)
                    {
                        continue;
                    }

                    ITypeSymbol?[] dispatched = Calls(action).Where(call =>
                        call.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.ValueText == "InvokeAsync")
                        .Select(call => call.ArgumentList.Arguments.FirstOrDefault()?.Expression)
                        .Select(argument => argument == null ? null : controller.GetTypeInfo(argument).Type).ToArray();
                    if (dispatched.Contains(request, SymbolEqualityComparer.Default))
                    {
                        continue;
                    }

                    // Require the same bound overload. A helper or unresolved call could hide dispatch.
                    bool confirmed = matches is [{ Target: { } target }] &&
                        local.Length == 1 && SymbolEqualityComparer.Default.Equals(local[0].Target, target) &&
                        SameInputs(matches[0], local[0], handler.ParameterList.Parameters[0].Identifier.ValueText) &&
                        Calls(action).All(call => IsReadOrProjection(controller, call, target));
                    string review = confirmed ? "Consolidate" : "Investigate";
                    string owner = ((ClassDeclarationSyntax)action.Parent!).Identifier.ValueText;
                    yield return new Finding(confirmed, $"{review} {owner}.{action.Identifier.ValueText} in {action.SyntaxTree.FilePath}. " +
                        $"Both it and {handler.SyntaxTree.FilePath} call {matches[0].Name}. " +
                        $"Verify the owner of {request.Name} before removing or dispatching it.");
                }
            }
        }
    }

    // Match simple forwarding such as category -> query.Category and ct -> ct.
    // Literals, transformations and named arguments need review.
    private static bool SameInputs(RepositoryCall action, RepositoryCall handler, string request)
    {
        SeparatedSyntaxList<ArgumentSyntax> left = action.Arguments.Arguments;
        SeparatedSyntaxList<ArgumentSyntax> right = handler.Arguments.Arguments;
        return left.Count == right.Count && left.Zip(right).All(pair =>
            pair.First.NameColon == null && pair.Second.NameColon == null &&
            pair.First.Expression is IdentifierNameSyntax name &&
            string.Equals(name.Identifier.ValueText, pair.Second.Expression switch
            {
                IdentifierNameSyntax argument => argument.Identifier.ValueText,
                MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax owner } access
                    when owner.Identifier.ValueText == request => access.Name.Identifier.ValueText,
                _ => null
            }, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsReadOrProjection(SemanticModel model, InvocationExpressionSyntax call, IMethodSymbol repository)
    {
        IMethodSymbol? method = model.GetSymbolInfo(call).Symbol as IMethodSymbol;
        return SymbolEqualityComparer.Default.Equals(repository, method)
            || (method?.ContainingType?.ToDisplayString(), method?.Name) is
                ("System.Linq.Enumerable", "Select" or "ToList" or "ToArray") or
                ("Microsoft.AspNetCore.Mvc.ControllerBase", "Ok");
    }

    private static IEnumerable<RepositoryCall> RepositoryCalls(MethodDeclarationSyntax method, SemanticModel model)
    {
        foreach (InvocationExpressionSyntax call in Calls(method))
        {
            if (call.Expression is MemberAccessExpressionSyntax member &&
                model.GetTypeInfo(member.Expression).Type is { } receiver &&
                receiver.Name.EndsWith("Repository", StringComparison.Ordinal))
            {
                yield return new RepositoryCall($"{receiver.ToDisplayString()}.{member.Name.Identifier.ValueText}",
                    model.GetSymbolInfo(call).Symbol as IMethodSymbol, call.ArgumentList);
            }
        }
    }

    private static IEnumerable<InvocationExpressionSyntax> Calls(MethodDeclarationSyntax method) =>
        method.DescendantNodes().OfType<InvocationExpressionSyntax>();
}
