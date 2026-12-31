using System.Reflection;
using Mono.Cecil;
using Wallow.Modules.Registry;
using Wallow.Shared.Infrastructure.AsyncApi;
using Wallow.Shared.Infrastructure.Modules;

namespace Wallow.Architecture.Tests;

public sealed class PublicEventCatalogTests
{
    [Fact]
    public void CatalogMatchesContractProjectsOnDiskIndependentlyOfHandlerRegistration()
    {
        DirectoryInfo? api = new(AppContext.BaseDirectory);
        while (api is not null && !File.Exists(Path.Combine(api.FullName, "Wallow.slnx")))
        {
            api = api.Parent;
        }

        string[] projects = Directory.GetFiles(Path.Combine(api!.FullName, "src"), "*.Contracts.csproj", SearchOption.AllDirectories);
        PublicEventContracts.Assemblies.Select(assembly => assembly.GetName().Name).Should()
            .BeEquivalentTo(projects.Select(Path.GetFileNameWithoutExtension));
        PublicEventContracts.Assemblies.Should().OnlyHaveUniqueItems().And
            .NotIntersectWith(WallowModuleRegistry.All.SelectMany(module => module.HandlerAssemblies));
    }

    [Fact]
    public void EveryDeclarationHasAKnownPublicationAndConsumptionStatus()
    {
        Assembly[] handlers = [typeof(IWallowModule).Assembly, typeof(Wallow.Api.WallowModules).Assembly,
            .. WallowModuleRegistry.All.SelectMany(module => module.HandlerAssemblies)];
        IReadOnlyList<EventFlowInfo> flows = new EventFlowDiscovery().Discover(PublicEventContracts.Assemblies, handlers);
        flows.Should().HaveCount(47, "review the producer and consumer inventory when adding a public contract");
        flows.Select(flow => flow.EventTypeName).Should().OnlyHaveUniqueItems("AsyncAPI uses these names as keys");
        string[] declarationOnly = ["EmailSentEvent", "PushSentEvent", "SmsSentEvent", "NotificationCreatedEvent"];
        string[] publishedWithoutConsumers = ["OrganizationArchivedEvent", "OrganizationReactivatedEvent",
            "UserEmailChangedEvent", "UserEmailChangeRequestedEvent",
            "OrganizationSettingsUpdatedEvent", "UserMfaBackupCodesRegeneratedEvent", "UserMfaDisabledEvent",
            "UserMfaEnabledEvent", "UserMfaLockoutClearedEvent"];
        flows.Where(flow => flow.Consumers.Count == 0).Select(flow => flow.EventTypeName).Should()
            .BeEquivalentTo(declarationOnly.Concat(publishedWithoutConsumers));

        // Include controllers as well as background delivery code. A type reference or declaration
        // alone is not a producer. Look for calls to Wallow's actual publication boundaries.
        Assembly[] modules = [.. TestConstants.AllModules.SelectMany(name =>
            ModuleLayout.Layers(name).Select(layer => ModuleLayout.Load(name, layer)))];
        HashSet<string> contracts = flows.Select(flow => flow.ExchangeName).ToHashSet(StringComparer.Ordinal);
        HashSet<string> publications = modules.Concat(handlers).Distinct()
            .SelectMany(assembly => PublishedTypes(assembly, contracts)).ToHashSet(StringComparer.Ordinal);
        publications.Should().BeEquivalentTo(flows.Where(flow => !declarationOnly.Contains(flow.EventTypeName))
            .Select(flow => flow.ExchangeName));
    }

    private static IEnumerable<string> PublishedTypes(Assembly assembly, HashSet<string> contracts)
    {
        using AssemblyDefinition image = AssemblyDefinition.ReadAssembly(assembly.Location);
        foreach (MethodDefinition method in image.MainModule.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody))
        {
            MethodReference[] calls = method.Body.Instructions.Select(instruction => instruction.Operand)
                .OfType<MethodReference>().ToArray();
            foreach (GenericInstanceMethod call in calls.OfType<GenericInstanceMethod>()
                .Where(call => call.Name is "PublishAsync" or "CommitAndPublishAsync" or "CommitAsync"))
            {
                foreach (TypeReference argument in call.GenericArguments.Where(argument => contracts.Contains(argument.FullName)))
                {
                    yield return argument.FullName;
                }
            }

            // Branding's non-generic repository accepts IIntegrationEvent. The caller obtains
            // a concrete record from its mapper before passing it to the repository.
            if (calls.Any(call => call.Name == "SaveChangesAndPublishAsync"))
            {
                foreach (MethodReference mapper in calls.Where(call => contracts.Contains(call.ReturnType.FullName)))
                {
                    yield return mapper.ReturnType.FullName;
                }
            }
        }
    }
}
