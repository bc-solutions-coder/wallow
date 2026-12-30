using System.Diagnostics.Metrics;
using System.Diagnostics;
using Wallow.Shared.Infrastructure.Core.Middleware;
using Wallow.Shared.Kernel.Domain;
using Wolverine;

namespace Wallow.Shared.Infrastructure.Tests.Middleware;

public class WolverineModuleTaggingMiddlewareAdditionalTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AttemptRecordsDurationAndOutcomeOnceAndDoesNotModifyMessageMetadata(bool success)
    {
        using MeterListener listener = new();
        List<string> statuses = [];
        List<double> timings = [];
        listener.InstrumentPublished = (instrument, owner) =>
        {
            if (instrument.Name.EndsWith(".messaging.messages_total", StringComparison.Ordinal)
                || instrument.Name.EndsWith(".messaging.message_duration", StringComparison.Ordinal))
            {
                owner.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            if (tags.ToArray().Any(t => t.Key == "message_type" && Equals(t.Value, nameof(FakeModuleMessage))))
            {
                statuses.Add((string)tags.ToArray().Single(t => t.Key == "status").Value!);
            }
        });
        listener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
        {
            if (tags.ToArray().Any(t => t.Key == "message_type" && Equals(t.Value, nameof(FakeModuleMessage))))
            {
                timings.Add(value);
            }
        });
        listener.Start();
        Envelope envelope = new(new FakeModuleMessage());
        for (int retry = 0; retry < 2; retry++)
        {
            MessageDeliveryTiming state = WolverineModuleTaggingMiddleware.Before(envelope);
            if (success) { WolverineModuleTaggingMiddleware.After(envelope, state); }
            WolverineModuleTaggingMiddleware.Finally(envelope, state);
        }

        statuses.Should().HaveCount(2).And.OnlyContain(status => status == (success ? "success" : "failure"));
        timings.Should().HaveCount(2).And.OnlyContain(value => value >= 0);
        envelope.Headers.Should().NotContainKey("wallow.messaging.start_timestamp");
    }

    [Fact]
    public void Before_WithTenantIdHeader_DoesNotExposeTenantOnActivity()
    {
        using Activity activity = new("test");
        activity.Start();
        Activity.Current = activity;
        Envelope envelope = new(new FakeModuleMessage());
        envelope.Headers["X-Tenant-Id"] = "tenant-abc";

        WolverineModuleTaggingMiddleware.Before(envelope);

        activity.GetTagItem("wallow.tenant_id").Should().BeNull();
    }

    [Fact]
    public void Before_WithEmptyTenantIdHeader_DoesNotSetTag()
    {
        using Activity activity = new("test");
        activity.Start();
        Activity.Current = activity;
        Envelope envelope = new(new FakeModuleMessage());
        envelope.Headers["X-Tenant-Id"] = string.Empty;

        WolverineModuleTaggingMiddleware.Before(envelope);

        activity.GetTagItem("wallow.tenant_id").Should().BeNull();
    }

    [Fact]
    public void Before_WithDomainEvent_DoesNotThrow()
    {
        Activity.Current = null;
        Envelope envelope = new(new FakeDomainEvent());

        Action act = () => WolverineModuleTaggingMiddleware.Before(envelope);

        act.Should().NotThrow();
    }

    private sealed class FakeModuleMessage;

    private sealed record FakeDomainEvent : DomainEvent;
}
