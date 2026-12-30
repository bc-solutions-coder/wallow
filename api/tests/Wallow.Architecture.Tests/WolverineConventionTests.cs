using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using NetArchTest.Rules;
using Wallow.Modules.Registry;
using Wallow.Shared.Contracts;

#pragma warning disable CA1024 // Keep callable MemberData factories.
#pragma warning disable CA1310 // These checks inspect CLR type names.

namespace Wallow.Architecture.Tests;

public class WolverineConventionTests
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
    public void Handlers_ShouldHave_HandleOrHandleAsyncMethod(string moduleName)
    {
        // Scan the registered assemblies, including static consumers. ASP.NET Core's
        // requirement handlers implement a different protocol in the same runtime.
        Type[] handlerTypes = WallowModuleRegistry.All.Single(module => module.Name == moduleName)
            .HandlerAssemblies.SelectMany(assembly => assembly.GetTypes())
            .Where(type => type.IsClass && !type.IsNested && (!type.IsAbstract || type.IsSealed)
                && type.Name.EndsWith("Handler", StringComparison.Ordinal)
                && !typeof(IAuthorizationHandler).IsAssignableFrom(type))
            .ToArray();

        foreach (Type handler in handlerTypes)
        {
            MethodInfo[] methods = handler.GetMethods(
                BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);

            bool hasHandleMethod = methods.Any(m =>
                m.Name is "Handle" or "HandleAsync");

            hasHandleMethod.Should().BeTrue(
                $"Handler {handler.FullName} should have a public Handle or HandleAsync method " +
                "following Wolverine conventions");
        }
    }

    [Theory]
    [MemberData(nameof(GetModuleNames))]
    public void DomainEvents_ShouldFollowPastTenseNaming(string moduleName)
    {
        Assembly domainAssembly = ModuleLayout.Load(moduleName, "Domain");

        List<Type> domainEventTypes = Types.InAssembly(domainAssembly)
            .That()
            .HaveNameEndingWith("DomainEvent")
            .And()
            .AreNotAbstract()
            .GetTypes()
            .ToList();

        string[] pastTenseSuffixes =
        [
            "CreatedDomainEvent", "UpdatedDomainEvent", "DeletedDomainEvent",
            "RemovedDomainEvent", "AddedDomainEvent", "ChangedDomainEvent",
            "IssuedDomainEvent", "PaidDomainEvent", "CancelledDomainEvent",
            "CompletedDomainEvent", "StartedDomainEvent", "StoppedDomainEvent",
            "ArchivedDomainEvent", "PublishedDomainEvent", "SubmittedDomainEvent",
            "ApprovedDomainEvent", "RejectedDomainEvent", "ExpiredDomainEvent",
            "SentDomainEvent", "ReceivedDomainEvent", "ResolvedDomainEvent",
            "ScheduledDomainEvent", "TriggeredDomainEvent", "ProcessedDomainEvent",
            "OverdueDomainEvent", "ActivatedDomainEvent", "DeactivatedDomainEvent",
            "SkippedDomainEvent", "FailedDomainEvent", "BookedDomainEvent",
            "ReleasedDomainEvent", "ReservedDomainEvent", "AdjustedDomainEvent",
            "FulfilledDomainEvent", "PlacedDomainEvent", "RectifiedDomainEvent",
            "ErasedDomainEvent", "RequestedDomainEvent", "RegisteredDomainEvent",
            "LoggedDomainEvent", "MentionedDomainEvent", "PostedDomainEvent",
            "UploadedDomainEvent", "DownloadedDomainEvent", "GeneratedDomainEvent",
            "ConfiguredDomainEvent", "EnabledDomainEvent", "DisabledDomainEvent",
            "ConnectedDomainEvent", "DisconnectedDomainEvent", "SuspendedDomainEvent",
            "RestoredDomainEvent", "MovedDomainEvent", "RenamedDomainEvent",
            "AssignedDomainEvent", "UnassignedDomainEvent", "ClosedDomainEvent",
            "OpenedDomainEvent", "MergedDomainEvent", "SplitDomainEvent",
            "TransferredDomainEvent", "LinkedDomainEvent", "UnlinkedDomainEvent",
            "ReadDomainEvent", "EditedDomainEvent", "HeldDomainEvent",
            "ConfirmedDomainEvent", "AnonymizedDomainEvent"
        ];

        foreach (Type domainEvent in domainEventTypes)
        {
            bool followsPastTense = pastTenseSuffixes.Any(suffix =>
                domainEvent.Name.EndsWith(suffix));

            followsPastTense.Should().BeTrue(
                $"Domain event {domainEvent.FullName} should use past-tense naming " +
                "(e.g., InvoiceCreatedDomainEvent, PaymentCreatedDomainEvent)");
        }
    }

    [Fact]
    public void IntegrationEventContracts_ShouldBeRecords()
    {
        List<Type> integrationEventTypes = PublicEventContracts.Assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => !type.IsAbstract && !type.IsInterface &&
                (type.Name.EndsWith("Event", StringComparison.Ordinal) || typeof(IIntegrationEvent).IsAssignableFrom(type)))
            .ToList();
        integrationEventTypes.Should().NotBeEmpty();

        foreach (Type eventType in integrationEventTypes)
        {
            typeof(IIntegrationEvent).IsAssignableFrom(eventType).Should().BeTrue(
                $"{eventType.FullName} must implement the public event contract");
            bool isRecord = eventType.GetMethod("<Clone>$") is not null;

            isRecord.Should().BeTrue(
                $"Integration event {eventType.FullName} should be a record " +
                "for immutability and serialization");
        }
    }
}
