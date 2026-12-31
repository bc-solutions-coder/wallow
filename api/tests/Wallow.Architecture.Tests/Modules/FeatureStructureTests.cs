using System.Reflection;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Wallow.Inquiries.Api.Controllers;
using Wallow.Notifications.Infrastructure.Modules;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Contracts.Storage.Commands;
using Wallow.Shared.Infrastructure.AsyncApi;

namespace Wallow.Architecture.Tests.Modules;

public sealed class FeatureStructureTests
{
    [Theory]
    [InlineData("Submit", "SubmitInquiry", "Command")]
    [InlineData("GetAll", "GetInquiries", "Query")]
    [InlineData("GetById", "GetInquiryById", "Query")]
    [InlineData("GetSubmitted", "GetSubmittedInquiries", "Query")]
    [InlineData("GetSummaries", "GetInquirySummaries", "Query")]
    [InlineData("GetSubmittedSummaries", "GetSubmittedInquirySummaries", "Query")]
    [InlineData("UpdateStatus", "UpdateInquiryStatus", "Command")]
    [InlineData("AddComment", "AddInquiryComment", "Command")]
    [InlineData("GetComments", "GetInquiryComments", "Query")]
    public void InquiryActionsHaveOneHandlerAndColocatedSources(string action, string feature, string kind)
    {
        Type controller = typeof(InquiriesController);
        controller.GetMethod(action)!.GetCustomAttribute<HttpMethodAttribute>().Should().NotBeNull();
        Type[] types = controller.Assembly.GetTypes();
        Type request = types.Single(type => type.Name == feature + kind);
        Type handler = Consumers([controller.Assembly], request).Single();
        handler.Name.Should().Be(feature + "Handler");
        string directory = Path.Combine(ModulesDirectory(), "Inquiries", "Wallow.Inquiries", "Features", feature);
        string[] files = Directory.GetFiles(directory, "*.cs").Select(path => Path.GetFileName(path)).ToArray();
        files.Should().Contain([$"InquiriesController.{feature}.cs", request.Name + ".cs", handler.Name + ".cs"]);
        if (kind == "Command")
        {
            Type validator = typeof(IValidator<>).MakeGenericType(request);
            types.Where(validator.IsAssignableFrom).Should().ContainSingle().Which.Name.Should().Be(feature + "Validator");
            files.Should().Contain(feature + "Validator.cs");
        }
    }

    [Fact]
    public void EachMigratedRequestHasOneHandlerAcrossAllEnabledRuntimes()
    {
        Assembly[] runtimes = TestConstants.AllModules.Where(ModuleLayout.IsConsolidated)
            .Select(name => ModuleLayout.Load(name, "Runtime")).ToArray();
        Type[] requests = runtimes.SelectMany(runtime => runtime.GetTypes())
            .Where(type => !type.IsAbstract && !type.IsNested &&
                (type.Name.EndsWith("Command", StringComparison.Ordinal) || type.Name.EndsWith("Query", StringComparison.Ordinal)))
            .Append(typeof(UploadFileCommand)).ToArray();
        requests.Should().Contain(type => type.Assembly == typeof(InquiriesController).Assembly);
        Assembly[] handlers = Wallow.Modules.Registry.WallowModuleRegistry.All
            .SelectMany(module => module.HandlerAssemblies).Distinct().ToArray();
        foreach (Type request in requests)
        {
            Consumers(handlers, request).Should().ContainSingle(
                $"{request.FullName} requires exactly one handler. Use an integration event for fan-out.");
        }
    }

    [Fact]
    public void RequestDiscoveryExposesBothStaticAndInstanceDuplicates()
    {
        Consumers([typeof(DuplicateRequest).Assembly], typeof(DuplicateRequest)).Should()
            .BeEquivalentTo([typeof(FirstDuplicateRequestHandler), typeof(SecondDuplicateRequestHandler)]);
    }

    [Fact]
    public void EveryConsolidatedControllerActionBelongsToOneFeature()
    {
        foreach (string module in TestConstants.AllModules)
        {
            Assembly runtime = ModuleLayout.Load(module, "Api");
            string root = Path.Combine(ModulesDirectory(), module, runtime.GetName().Name!, "Features");
            foreach (Type controller in runtime.GetTypes().Where(type => type.IsSubclassOf(typeof(ControllerBase))))
            {
                string[] sources = Directory.GetFiles(root, $"{controller.Name}.*.cs", SearchOption.AllDirectories);
                MethodInfo[] actions = controller.GetMethods().Where(method => method.IsDefined(typeof(HttpMethodAttribute))).ToArray();
                string[] operations = sources.Select(path => ReadAction(path, controller.Name)).ToArray();
                string[] expected = actions
                    .Where(action => module != "Identity" || IdentityAdapterTests.IsOrdinary(controller, action))
                    .Select(action => action.Name).ToArray();
                operations.Should().BeEquivalentTo(expected, controller.FullName);

                foreach ((string source, string action) in sources.Zip(operations))
                {
                    string feature = Path.GetRelativePath(root, Path.GetDirectoryName(source)!);
                    FeatureTestCoverage.HasTest(module, feature, $"{controller.Name}.{action}")
                        .Should().BeTrue($"{controller.Name}.{action} needs a matching behavioral test for {feature}");
                }
            }
        }
    }

    private static string ReadAction(string path, string controller)
    {
        ClassDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetRoot()
            .DescendantNodes().OfType<ClassDeclarationSyntax>().Single(type => type.Identifier.ValueText == controller);
        declaration.Modifiers.Any(modifier => modifier.RawKind == (int)SyntaxKind.PartialKeyword)
            .Should().BeTrue(path);
        MethodDeclarationSyntax action = declaration.Members.OfType<MethodDeclarationSyntax>()
            .Where(method => method.Modifiers.Any(modifier => modifier.RawKind == (int)SyntaxKind.PublicKeyword))
            .Should().ContainSingle(path).Which;
        return action.Identifier.ValueText;
    }

    [Fact]
    public void MissingOrSkippedTestsCannotCoverAnOperation()
    {
        FeatureTestCoverage.ContainsTest("class Empty { public void Example() { } }", "Example").Should().BeFalse();
        FeatureTestCoverage.ContainsTest("class Empty { [Fact(Skip = \"later\")] public void Example() { } }", "Example")
            .Should().BeFalse();
        FeatureTestCoverage.ContainsTest("class Empty { [Fact] public void Different() { Assert.True(true); } }", "Example")
            .Should().BeFalse();
    }

    [Theory]
    [InlineData(typeof(InquirySubmittedEvent), 3)]
    [InlineData(typeof(InquiryStatusChangedEvent), 2)]
    [InlineData(typeof(InquiryCommentAddedEvent), 3)]
    public void PublicInquiryEventsKeepIndependentNotificationHandlers(Type message, int count)
    {
        message.Namespace.Should().Be("Wallow.Shared.Contracts.Inquiries.Events");
        message.Assembly.Should().NotBeSameAs(typeof(InquiriesController).Assembly);
        IReadOnlyList<Assembly> handlers = new NotificationsModule().HandlerAssemblies;
        Consumers(handlers, message).Should().HaveCount(count).And.OnlyHaveUniqueItems();
        EventFlowInfo flow = new EventFlowDiscovery().Discover([message.Assembly, .. handlers])
            .Single(item => item.EventType == message);
        flow.SourceModule.Should().Be("Inquiries");
        flow.Consumers.Should().HaveCount(count).And.OnlyContain(item => item.Module == "Notifications");
    }

    private static IEnumerable<Type> Consumers(IEnumerable<Assembly> assemblies, Type message) =>
        assemblies.SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(method => method.Name is "Handle" or "HandleAsync" && method.GetParameters().FirstOrDefault()?.ParameterType == message)
            .Select(method => method.DeclaringType!);

    internal static string ModulesDirectory()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Wallow.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory!.FullName, "src", "Modules");
    }
}

// This test assembly is excluded from runtime handler discovery.
public sealed record DuplicateRequest;

public static class FirstDuplicateRequestHandler
{
    public static void Handle(DuplicateRequest request) => ArgumentNullException.ThrowIfNull(request);
}

public sealed class SecondDuplicateRequestHandler
{
    public Task HandleAsync(DuplicateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.CompletedTask;
    }
}
