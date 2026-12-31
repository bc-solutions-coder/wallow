using System.Diagnostics;
using System.Reflection;
using Wallow.Shared.Contracts.Billing.Events;
using Wallow.Shared.Contracts.TestSales.Events;
using Wallow.Shared.Infrastructure.AsyncApi;
using Wallow.Shared.Infrastructure.Core.Middleware;
using Wallow.TestBilling.Application.Sagas;
using Wolverine;
using Wolverine.Attributes;

namespace Wallow.Shared.Infrastructure.Tests.AsyncApi;

public sealed class ConsumerDiscoveryTests
{
    [Fact]
    public void DuplicatedAssemblyInputsDoNotRepeatStartsOrContinuations()
    {
        Assembly source = typeof(TestOrderPlacedEvent).Assembly;
        IReadOnlyList<EventFlowInfo> flows = new EventFlowDiscovery().Discover([source, source], [source, source]);
        EventFlowInfo start = flows.Single(flow => flow.EventType == typeof(TestOrderPlacedEvent));
        start.SagaTrigger.Should().BeTrue();
        start.Consumers.Where(handler => handler.IsSaga).Should()
            .ContainSingle(handler => handler.HandlerTypeName == nameof(TestOrderSaga) && handler.HandlerMethodName == "Start");
        start.Consumers.Should().OnlyHaveUniqueItems();

        EventFlowInfo continuation = flows.Single(flow => flow.EventType == typeof(TestInvoicePaidEvent));
        continuation.SagaTrigger.Should().BeFalse();
        continuation.Consumers.Where(handler => handler.IsSaga).Select(handler => handler.HandlerMethodName)
            .Should().BeEquivalentTo(["Handle", "HandleAsync"]);
    }

    [Fact]
    public void ContractSourcesDoNotRegisterHandlers()
    {
        Assembly source = typeof(TestOrderPlacedEvent).Assembly;
        EventFlowDiscovery discovery = new();
        discovery.Discover([source], []).Should().NotBeEmpty().And.OnlyContain(flow => flow.Consumers.Count == 0);
        discovery.Discover([], [source]).Should().BeEmpty();
    }

    [Fact]
    public void IgnoredAndUnregisteredMethodsDoNotBecomeSubscriptions()
    {
        Assembly source = typeof(TestOrphanEvent).Assembly;
        EventFlowInfo orphan = new EventFlowDiscovery().Discover([source], [source])
            .Single(flow => flow.EventType == typeof(TestOrphanEvent));

        orphan.Consumers.Should().BeEmpty();
    }

    [Fact]
    public void DeliveryTagsUseTheEventSourceRatherThanTheReceivingModule()
    {
        using Activity activity = new("delivery");
        activity.Start();
        WolverineModuleTaggingMiddleware.Before(new Envelope(new TestOrderPlacedEvent()));
        activity.GetTagItem("wallow.module").Should().Be("TestSales");
        activity.GetTagItem("message_type").Should().Be(nameof(TestOrderPlacedEvent));
    }
}

public static class UnregisteredHandlers
{
    public static void Handle(TestOrphanEvent _) { }
}

[WolverineIgnore]
public static class IgnoredHandler
{
    public static void Handle(TestOrphanEvent _) { }
}

public static class OptOutConsumer
{
    [WolverineIgnore]
    public static void Handle(TestOrphanEvent _) { }
}
