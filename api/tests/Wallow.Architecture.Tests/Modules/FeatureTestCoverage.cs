using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Wallow.Architecture.Tests.Modules;

internal static class FeatureTestCoverage
{
    // Multi-operation scenarios keep their shared setup. Each entry names an executable test,
    // so moving, renaming or skipping that test breaks the association.
    private sealed record SharedTest(string Path, string Method);

    private static readonly string _tests = Path.Combine(FeatureStructureTests.ModulesDirectory(), "..", "..", "tests");
    private static readonly Dictionary<string, SharedTest> _sharedTests = JsonSerializer.Deserialize<Dictionary<string, SharedTest>>(
        File.ReadAllText(Path.Combine(_tests, "Wallow.Architecture.Tests", "Modules", "SharedFeatureTests.json")))!;

    public static bool HasTest(string module, string feature, string action)
    {
        if (_sharedTests.TryGetValue(action, out SharedTest? shared))
        {
            return ContainsTest(File.ReadAllText(Path.Combine(_tests, shared.Path)), shared.Method);
        }

        string mirror = Path.Combine(_tests, "Modules", module, $"Wallow.{module}.Tests", "Features", feature);
        return Directory.Exists(mirror) && Directory.EnumerateFiles(mirror, "*.cs")
            .Any(path => ContainsTest(File.ReadAllText(path), null));
    }

    internal static bool ContainsTest(string source, string? methodName) =>
        CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(method => methodName is null || method.Identifier.ValueText == methodName)
            .Any(method => method.AttributeLists.SelectMany(list => list.Attributes)
                .Any(attribute => attribute.Name.ToString() is "Fact" or "Theory" &&
                    attribute.ArgumentList?.Arguments.Any(argument => argument.NameEquals?.Name.Identifier.ValueText == "Skip") != true)
                && method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any());
}
