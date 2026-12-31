using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Wallow.Architecture.Tests.Modules;

public sealed class RequestOwnershipTests
{
    [Fact]
    public void ReportPossibleDuplicateReadsAtTheHttpEdge()
    {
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
            CSharpCompilation compilation = CSharpCompilation.Create("Ownership", sources,
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                 MetadataReference.CreateFromFile(ModuleLayout.Load(module, "Api").Location)]);

            foreach (string finding in Findings(compilation))
            {
                TestContext.Current.AddWarning(finding);
            }
        }
    }

    [Theory]
    [InlineData("return catalog.Read();", "Consolidate")]
    [InlineData("return bus.InvokeAsync(shared);", null)]
    [InlineData("return bus.InvokeAsync(new LocalQuery());", null)]
    [InlineData("var query = new LocalQuery(); catalog.Read(); return bus.InvokeAsync(query);", null)]
    [InlineData("bus.InvokeAsync(unknown); return catalog.Read();", "Investigate")]
    [InlineData("return other.Read();", null)]
    public void OnlyARepeatedRepositoryCallWithAnUnusedLocalRequestIsReported(string body, string? expected)
    {
        CSharpCompilation compilation = CSharpCompilation.Create("Fixture", [
            Parse("""
                interface ICatalogRepository { int Read(); }
                interface IOtherRepository { int Read(); }
                interface IBus { int InvokeAsync(object message); }
                class SharedQuery;
                partial class ItemsController(ICatalogRepository catalog, IOtherRepository other, IBus bus);
                """, path: "ItemsController.cs"),
            Parse($$"""
                partial class ItemsController
                {
                    public int List(SharedQuery shared, dynamic unknown) { {{body}} }
                }
                """, path: "List/ItemsController.List.cs"),
            Parse("""
                class LocalQuery;
                class LocalHandler(ICatalogRepository source) { public int Handle(LocalQuery query) => source.Read(); }
                """, path: "List/LocalHandler.cs"),
            Parse("""
                class ListTests(IBus bus) { void Test() => bus.InvokeAsync(new LocalQuery()); }
                """, path: "List/ListTests.cs")
        ], [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);

        if (expected == null)
        {
            Findings(compilation).Should().BeEmpty();
            return;
        }

        Findings(compilation).Should().ContainSingle().Which.Should().StartWith(expected)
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

    private static IEnumerable<string> Findings(CSharpCompilation compilation)
    {
        foreach (IGrouping<string?, SyntaxTree> feature in compilation.SyntaxTrees.GroupBy(file => Path.GetDirectoryName(file.FilePath)))
        {
            MethodDeclarationSyntax[] methods = feature.SelectMany(file => file.GetRoot().DescendantNodes())
                .OfType<MethodDeclarationSyntax>().ToArray();
            foreach (MethodDeclarationSyntax handler in methods.Where(method => method.Identifier.ValueText is "Handle" or "HandleAsync"))
            {
                SemanticModel model = compilation.GetSemanticModel(handler.SyntaxTree);
                ITypeSymbol? request = model.GetDeclaredSymbol(handler)?.Parameters.FirstOrDefault()?.Type;
                if (request == null || !request.Locations.Any(location => feature.Contains(location.SourceTree)))
                {
                    continue;
                }

                foreach (MethodDeclarationSyntax action in methods.Where(method =>
                    method.Parent is ClassDeclarationSyntax type && type.Identifier.ValueText.EndsWith("Controller", StringComparison.Ordinal)))
                {
                    SemanticModel controller = compilation.GetSemanticModel(action.SyntaxTree);
                    string[] duplicates = RepositoryCalls(action, controller).Intersect(RepositoryCalls(handler, model), StringComparer.Ordinal).ToArray();
                    if (duplicates.Length == 0)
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

                    string review = dispatched.Any(type => type is null or { TypeKind: TypeKind.Dynamic or TypeKind.Error }
                        or { SpecialType: SpecialType.System_Object }) ? "Investigate dynamic dispatch" : "Consolidate";
                    yield return $"{review} in {action.SyntaxTree.FilePath} ({action.Identifier.ValueText}). " +
                        $"Both it and {handler.SyntaxTree.FilePath} call {string.Join(", ", duplicates)}. " +
                        $"Verify the owner of {request.Name} before removing or dispatching it.";
                }
            }
        }
    }

    private static IEnumerable<string> RepositoryCalls(MethodDeclarationSyntax method, SemanticModel model)
    {
        foreach (MemberAccessExpressionSyntax member in Calls(method).Select(call => call.Expression).OfType<MemberAccessExpressionSyntax>())
        {
            ITypeSymbol? receiver = model.GetTypeInfo(member.Expression).Type;
            if (receiver?.Name.EndsWith("Repository", StringComparison.Ordinal) == true)
            {
                yield return $"{receiver.ToDisplayString()}.{member.Name.Identifier.ValueText}";
            }
        }
    }

    private static IEnumerable<InvocationExpressionSyntax> Calls(MethodDeclarationSyntax method) =>
        method.DescendantNodes().OfType<InvocationExpressionSyntax>();
}
