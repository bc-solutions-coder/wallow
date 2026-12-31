using Wallow.Notifications.Domain.Delivery;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Domain.Channels.Sms.Entities;

/// <summary>One registration, at most one destination. Keep the receipt after discarding the payload.</summary>
public sealed class WelcomeSms : ITenantScoped
{
    public TenantId TenantId { get; init; }
    public Guid EventId { get; private init; }
    public DateTimeOffset ExpiresAt { get; private init; }
    public string? ProtectedPayload { get; private set; }
    public string? RouteRevision { get; private init; }
    public int Segments { get; private init; }
    public DeliveryStatus Status { get; private set; }
    public string? Reason { get; private set; }
    public DateTimeOffset? DueAt { get; private set; }
    public DateTimeOffset? AttemptedAt { get; private set; }
    public int Attempts { get; private set; }
    public Guid Version { get; private set; } = Guid.NewGuid();

    private WelcomeSms() { }

    internal static WelcomeSms Record(TenantId tenant, Guid eventId, DateTimeOffset expiresAt,
        DeliveryStatus status, string reason)
    {
        if (status is not (DeliveryStatus.Suppressed or DeliveryStatus.Failed or DeliveryStatus.Blocked))
        {
            throw new ArgumentOutOfRangeException(nameof(status));
        }
        return new() { TenantId = tenant, EventId = eventId, ExpiresAt = expiresAt, Status = status, Reason = reason };
    }

    internal static WelcomeSms Queue(TenantId tenant, Guid eventId, DateTimeOffset expiresAt, DateTimeOffset now,
        string payload, string revision, int segments) => new()
        {
            TenantId = tenant,
            EventId = eventId,
            ExpiresAt = expiresAt,
            DueAt = now,
            ProtectedPayload = payload,
            RouteRevision = revision,
            Segments = segments,
            Status = DeliveryStatus.Pending
        };

    internal DeliveryProgress Progress => new(Status, DueAt, ExpiresAt, Attempts, AttemptedAt, Reason);

    internal void Apply(DeliveryProgress progress)
    {
        Status = progress.Status;
        DueAt = progress.DueAt;
        Attempts = progress.RetryCount;
        AttemptedAt = progress.AttemptedAt;
        Reason = progress.FailureReason;
        Version = Guid.NewGuid();
        if (DueAt is null)
        {
            ProtectedPayload = null;
        }
    }
}

/// <summary>Conservative per-tenant cost bound. Reservations survive crashes and uncertain responses.</summary>
internal sealed class SmsBudget(TenantId tenantId, DateOnly day) : ITenantScoped
{
    public TenantId TenantId { get; init; } = tenantId;
    public DateOnly Day { get; } = day;
    public int Reserved { get; private set; }

    public void Release(int segments)
    {
        if (segments <= 0 || segments > Reserved)
        {
            throw new ArgumentOutOfRangeException(nameof(segments));
        }
        Reserved -= segments;
    }

    public bool TryReserve(int segments, int limit)
    {
        if (segments <= 0 || limit < segments || Reserved > limit - segments)
        {
            return false;
        }
        Reserved += segments;
        return true;
    }
}
