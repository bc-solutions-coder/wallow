using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Infrastructure.Core.Messaging;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;
using Wolverine.Persistence.Durability;
using Wolverine.Tracking;

namespace Wallow.Api.Tests.Integration;

/// <summary>
/// Checks that a poisoned email event reaches persistent dead-letter storage and degrades the DLQ health entry.
/// The readiness response must omit that entry.
/// </summary>
[Collection(nameof(ApiIntegrationTestCollection))]
[Trait("Category", "Integration")]
public sealed class DeadLetterObservabilityTests(WallowApiFactory factory)
{
    /// <summary>
    /// Invalid recipient used to trigger email validation failure.
    /// </summary>
    private const string PoisonedRecipient = "dlq-observability-probe-not-an-email";

    private static readonly TimeSpan _trackingTimeout = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task RetryExhaustion_LandsInTheDlq_AndDegradesTheHealthEndpoint()
    {
        long failedAttempts = 0;
        using MeterListener measurements = new();
        measurements.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Name.EndsWith(".messaging.messages_total", StringComparison.Ordinal))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        measurements.SetMeasurementEventCallback<long>((_, count, tags, _) =>
        {
            if (tags.ToArray().Any(t => t.Key == "message_type" && Equals(t.Value, nameof(InquiryStatusChangedEvent)))
                && tags.ToArray().Any(t => t.Key == "status" && Equals(t.Value, "failure")))
            {
                Interlocked.Add(ref failedAttempts, count);
            }
        });
        measurements.Start();
        ITrackedSession session = await factory.Services.TrackActivity()
            .DoNotAssertOnExceptionsDetected()
            .Timeout(_trackingTimeout)
            .PublishMessageAndWaitAsync(new InquiryStatusChangedEvent
            {
                InquiryId = Guid.NewGuid(),
                OldStatus = "New",
                NewStatus = "Reviewed",
                ChangedAt = DateTime.UtcNow,
                SubmitterEmail = PoisonedRecipient
            }, TenantDelivery.For(TestConstants.TestTenantId, TestConstants.TestProductId));

        // Wolverine records MovedToErrorQueue as the terminal event for this path.
        // Its attempt number includes the initial delivery and all immediate retries.
        EnvelopeRecord deadLetter = session.MovedToErrorQueue.RecordsInOrder()
            .Where(record => record.Message is InquiryStatusChangedEvent)
            .Should().ContainSingle("exhaustion should move exactly one poisoned delivery to the error queue").Which;
        deadLetter.AttemptNumber.Should().BeGreaterThan(1);
        Interlocked.Read(ref failedAttempts).Should().Be(deadLetter.AttemptNumber,
            "each failed delivery must be measured exactly once");

        IMessageStore messageStore = factory.Services.GetRequiredService<IMessageStore>();
        int depth = await WaitForDeadLetterDepthAsync(messageStore);

        depth.Should().BeGreaterThan(
            0,
            "the dead-lettered envelope must be persisted where FetchCountsAsync can count it, " +
            "or the health check has nothing to observe");

        using HttpClient client = factory.CreateClient();

        // Read the detailed health body even when another check makes the HTTP status unsuccessful.
        using HttpResponseMessage health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        string healthBody = await health.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using JsonDocument healthDocument = JsonDocument.Parse(healthBody);
        JsonElement dlqEntry = healthDocument.RootElement.GetProperty("checks").EnumerateArray()
            .Single(check => check.GetProperty("name").GetString() == "wolverine-dlq");

        dlqEntry.GetProperty("status").GetString().Should().Be(
            "Degraded",
            "a non-empty dead-letter queue is degraded service: visible on /health, but never " +
            "a dead process");

        using HttpResponseMessage ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);
        string readyBody = await ready.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using JsonDocument readyDocument = JsonDocument.Parse(readyBody);

        readyDocument.RootElement.GetProperty("checks").EnumerateArray()
            .Select(check => check.GetProperty("name").GetString())
            .Should().NotContain(
                "wolverine-dlq",
                "the check must not carry the \"ready\" tag — a poison message failing " +
                "readiness would restart-loop the container without fixing anything");
    }

    /// <summary>
    /// Polls for a nonzero dead-letter count for up to 15 seconds.
    /// </summary>
    private static async Task<int> WaitForDeadLetterDepthAsync(IMessageStore messageStore)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        int depth = (await messageStore.Admin.FetchCountsAsync()).DeadLetter;

        while (depth == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250));
            depth = (await messageStore.Admin.FetchCountsAsync()).DeadLetter;
        }

        return depth;
    }
}
