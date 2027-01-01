using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Channels.Push.Identity;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Domain.Channels.Push.Entities;

internal enum PushOutcome { Pending, Suppressed, Blocked, Accepted, Failed, Unknown, Partial }

/// <summary>One immutable audience per self-test, including empty and opted-out audiences.</summary>
internal sealed class PushOperation : ITenantScoped
{
    public TenantId TenantId { get; init; }
    public required Guid SourceId { get; init; }
    public required UserId RecipientId { get; init; }
    public required string NotificationType { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public bool WebKeysUnavailable { get; init; }
    public string? ProtectedPayload { get; private set; }
    public PushOutcome Outcome { get; private set; } = PushOutcome.Suppressed;
    public Guid Version { get; private set; } = Guid.NewGuid();

    internal void Queue(string payload)
    {
        ProtectedPayload = payload;
        Outcome = PushOutcome.Pending;
    }

    internal void Aggregate(IEnumerable<DeliveryStatus> results)
    {
        // Every completion must advance the version, even if siblings are still pending.
        Version = Guid.NewGuid();
        HashSet<DeliveryStatus> states = [.. results];
        if (states.Overlaps([DeliveryStatus.Claimed, DeliveryStatus.Dispatching, DeliveryStatus.Pending]))
        {
            Outcome = PushOutcome.Pending;
            return;
        }

        ProtectedPayload = null;
        if (states.Count > 1)
        {
            Outcome = PushOutcome.Partial;
            return;
        }
        Outcome = states.Single() switch
        {
            DeliveryStatus.Accepted => PushOutcome.Accepted,
            DeliveryStatus.Suppressed => PushOutcome.Suppressed,
            DeliveryStatus.Blocked => PushOutcome.Blocked,
            DeliveryStatus.Failed => PushOutcome.Failed,
            _ => PushOutcome.Unknown
        };
    }
}

internal sealed class PushDelivery : ITenantScoped
{
    public TenantId TenantId { get; init; }
    public required Guid SourceId { get; init; }
    public required DeviceRegistrationId RegistrationId { get; init; }
    public required Guid Generation { get; init; }
    public required PushPlatform Platform { get; init; }
    public required string? RouteRevision { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
    public DeliveryStatus Status { get; private set; }
    public string? Reason { get; private set; }
    public DateTimeOffset? DueAt { get; private set; }
    public DateTimeOffset? AttemptedAt { get; private set; }
    public int Attempts { get; private set; }
    public Guid Version { get; private set; } = Guid.NewGuid();

    internal DeliveryProgress Progress => new(Status, DueAt, ExpiresAt, Attempts, AttemptedAt, Reason);

    internal void Apply(DeliveryProgress progress)
    {
        Status = progress.Status;
        DueAt = progress.DueAt;
        Attempts = progress.RetryCount;
        AttemptedAt = progress.AttemptedAt;
        Reason = progress.FailureReason;
        Version = Guid.NewGuid();
    }
}
