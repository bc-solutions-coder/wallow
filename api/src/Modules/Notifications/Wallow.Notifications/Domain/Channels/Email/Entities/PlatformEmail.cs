using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Delivery;

namespace Wallow.Notifications.Domain.Channels.Email.Entities;

/// <summary>Single-recipient Identity work. No tenant, bearer secret or rendered content.</summary>
public sealed class PlatformEmail
{
    public Guid OperationId { get; private init; }
    public string ProtectedDestination { get; private set; } = null!;
    public string RouteRevision { get; private init; } = null!;
    public DateTimeOffset ExpiresAt { get; private init; }
    public DateTimeOffset? DueAt { get; private set; }
    public DateTimeOffset? AttemptedAt { get; private set; }
    public EmailStatus Status { get; private set; }
    public int RetryCount { get; private set; }
    public string? FailureReason { get; private set; }
    public Guid Version { get; private set; }

    private PlatformEmail() { }

    internal PlatformEmail(Guid operationId, string protectedDestination, string revision, DateTimeOffset expiresAt,
        DateTimeOffset now, bool enabled)
    {
        OperationId = operationId;
        ProtectedDestination = enabled ? protectedDestination : string.Empty;
        RouteRevision = revision;
        ExpiresAt = expiresAt;
        Version = Guid.NewGuid();
        Status = enabled ? EmailStatus.Pending : EmailStatus.Suppressed;
        DueAt = enabled ? now : null;
        FailureReason = enabled ? null : "route-disabled";
    }

    internal DeliveryProgress Progress => new((DeliveryStatus)Status, DueAt, ExpiresAt, RetryCount, AttemptedAt, FailureReason);

    internal void Apply(DeliveryProgress progress)
    {
        Status = (EmailStatus)progress.Status;
        DueAt = progress.DueAt;
        RetryCount = progress.RetryCount;
        AttemptedAt = progress.AttemptedAt;
        FailureReason = progress.FailureReason;
        if (DueAt is null)
        {
            ProtectedDestination = string.Empty;
        }
        Version = Guid.NewGuid();
    }
}
