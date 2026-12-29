using Mono.Cecil;
using Wallow.Modules.Registry;
using Wallow.Shared.Infrastructure.Modules;
using Assembly = System.Reflection.Assembly;

namespace Wallow.Architecture.Tests;

public class HandlerIsolationTests
{
    // One inline invocation per caller, including the three that share PlatformSuspensionEmails.
    // Remove each entry with its migration. Never add an entry for a new handler.
    private static readonly string[] _remainingCallers =
    [
        "AccessRequestedNotificationHandler",
        "ClientPlatformSuspendedNotificationHandler",
        "EmailVerificationNotificationHandler",
        "EmailVerifiedNotificationHandler",
        "InquiryCommentAddedInAppHandler",
        "InquiryCommentAddedNotificationHandler",
        "InquiryStatusChangedNotificationHandler",
        "InquirySubmittedInAppHandler",
        "InquirySubmittedNotificationHandler",
        "InvitationCreatedNotificationHandler",
        "MagicLinkRequestedNotificationHandler",
        "OrganizationCreatedNotificationHandler",
        "OrganizationDeletedNotificationHandler",
        "OrganizationMemberAddedNotificationHandler",
        "OrganizationMemberRemovedNotificationHandler",
        "OrganizationPlatformSuspendedNotificationHandler",
        "OtpCodeRequestedNotificationHandler",
        "PasswordChangedNotificationHandler",
        "PasswordResetNotificationHandler",
        "UserRegisteredNotificationHandler",
        "UserRoleChangedNotificationHandler",
    ];

    [Fact]
    public void Handlers_ShouldNotInvokeOtherHandlers()
    {
        IEnumerable<Assembly> assemblies = WallowModuleRegistry.All
            .SelectMany(module => module.HandlerAssemblies)
            .Append(typeof(IWallowModule).Assembly)
            .Append(typeof(Api.WallowModules).Assembly)
            .Distinct();

        using DefaultAssemblyResolver resolver = new();
        resolver.AddSearchDirectory(AppContext.BaseDirectory);
        TypeDefinition[] handlers = assemblies
            .Select(assembly => resolver.Resolve(AssemblyNameReference.Parse(assembly.FullName!)))
            .SelectMany(assembly => assembly.MainModule.GetTypes())
            .Where(IsHandler)
            .ToArray();
        handlers.Should().NotBeEmpty();

        HashSet<string> handlerNames = handlers.Select(type => type.FullName).ToHashSet(StringComparer.Ordinal);
        IEnumerable<string> violations = handlers
            .SelectMany(type => type.Methods)
            .Where(method => method.IsConstructor || IsEntryPoint(method))
            .SelectMany(method => Violations(method, handlerNames));

        HashSet<string> remaining = _remainingCallers
            .Select(name => $"Wallow.Notifications.Application.EventHandlers.{name} invokes Wolverine inline")
            .ToHashSet(StringComparer.Ordinal);
        List<string> unexpected = [];
        foreach (string violation in violations)
        {
            // Removing each match also catches a second invocation from the same caller.
            if (!remaining.Remove(violation))
            {
                unexpected.Add(violation);
            }
        }

        unexpected.Should().BeEmpty("handlers must share application services instead of invoking handlers");
        remaining.Should().BeEmpty("migrated callers must be removed from the baseline");
    }

    private static IEnumerable<string> Violations(MethodDefinition method, HashSet<string> handlerNames)
    {
        string caller = method.DeclaringType.FullName;
        foreach (ParameterDefinition parameter in method.Parameters)
        {
            if (handlerNames.Contains(parameter.ParameterType.FullName))
            {
                yield return $"{caller} injects {parameter.ParameterType.FullName}";
            }
        }

        foreach (MethodReference call in Calls(method, []))
        {
            if (call.Name == "InvokeAsync" && call.DeclaringType.Scope.Name == "Wolverine")
            {
                yield return $"{caller} invokes Wolverine inline";
            }
            else if (call.Name is "Handle" or "HandleAsync" && handlerNames.Contains(call.DeclaringType.FullName))
            {
                yield return $"{caller} calls {call.FullName}";
            }
        }
    }

    private static bool IsEntryPoint(MethodDefinition method) =>
        method.IsPublic && method.Name is "Handle" or "HandleAsync";

    private static bool IsHandler(TypeDefinition type) =>
        type.IsClass && type.Methods.Any(IsEntryPoint) &&
        (type.Name.EndsWith("Handler", StringComparison.Ordinal) ||
         type.Name.EndsWith("Handlers", StringComparison.Ordinal) ||
         type.CustomAttributes.Any(a => a.AttributeType.FullName == "Wolverine.Attributes.WolverineHandlerAttribute"));

    // Walk local helpers, including async state machines, without loading external dependencies.
    private static IEnumerable<MethodReference> Calls(MethodDefinition method, HashSet<MethodDefinition> visited)
    {
        if (!method.HasBody || !visited.Add(method))
        {
            yield break;
        }

        MethodDefinition implementation = method;
        CustomAttribute? stateMachine = method.CustomAttributes.FirstOrDefault(a =>
            a.AttributeType.FullName == "System.Runtime.CompilerServices.AsyncStateMachineAttribute");
        if (stateMachine?.ConstructorArguments[0].Value is TypeDefinition stateType)
        {
            implementation = stateType.Methods.Single(m => m.Name == "MoveNext");
        }

        foreach (MethodReference call in implementation.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>())
        {
            yield return call;
            if (call.GetElementMethod() is MethodDefinition local && !IsEntryPoint(local))
            {
                foreach (MethodReference nested in Calls(local, visited))
                {
                    yield return nested;
                }
            }
        }

        visited.Remove(method);
    }
}
