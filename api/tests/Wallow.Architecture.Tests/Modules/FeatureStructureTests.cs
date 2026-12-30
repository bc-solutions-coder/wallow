using System.Reflection;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Wallow.Inquiries.Api.Controllers;
using Wallow.Notifications.Infrastructure.Modules;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Infrastructure.AsyncApi;

namespace Wallow.Architecture.Tests.Modules;

public sealed class FeatureStructureTests
{
    [Theory]
    [InlineData("Submit", "SubmitInquiry", "Command")]
    [InlineData("GetAll", "GetInquiries", "Query")]
    [InlineData("GetById", "GetInquiryById", "Query")]
    [InlineData("GetSubmitted", "GetSubmittedInquiries", "Query")]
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
    public void EveryConsolidatedControllerActionBelongsToOneFeature()
    {
        foreach (string module in TestConstants.AllModules.Where(ModuleLayout.IsConsolidated))
        {
            Assembly runtime = ModuleLayout.Load(module, "Runtime");
            string root = Path.Combine(ModulesDirectory(), module, $"Wallow.{module}", "Features");
            foreach (Type controller in runtime.GetTypes().Where(type => type.IsSubclassOf(typeof(ControllerBase))))
            {
                string[] sources = Directory.GetFiles(root, $"{controller.Name}.*.cs", SearchOption.AllDirectories)
                    .Select(File.ReadAllText).ToArray();
                MethodInfo[] actions = controller.GetMethods().Where(method => method.IsDefined(typeof(HttpMethodAttribute))).ToArray();
                sources.Length.Should().Be(actions.Length, controller.FullName);
                foreach (MethodInfo action in actions)
                {
                    sources.Should().ContainSingle(source => source.Contains($" {action.Name}(", StringComparison.Ordinal),
                        $"{controller.Name}.{action.Name} needs one partial action file under Features");
                }
            }
        }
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

    private static string ModulesDirectory()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Wallow.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory!.FullName, "src", "Modules");
    }
}
