using Wallow.Notifications.Domain.Channels.Email.Enums;

namespace Wallow.Notifications.Domain.Channels.Email.Entities;

/// <summary>Tenant and platform stores use identical leases and retry decisions.</summary>
internal readonly record struct DeliveryProgress(EmailStatus Status, DateTimeOffset? DueAt,
    DateTimeOffset? ExpiresAt, int RetryCount, DateTimeOffset? AttemptedAt, string? FailureReason)
{
    // DueAt doubles as the lease deadline while work is owned by a worker.
    public DeliveryProgress Claim(DateTimeOffset now)
    {
        if (DueAt is null || DueAt > now ||
            Status is not (EmailStatus.Pending or EmailStatus.Claimed or EmailStatus.Dispatching))
        {
            throw new InvalidOperationException("Message is not due.");
        }

        if (Status == EmailStatus.Dispatching)
        {
            return Transition(EmailStatus.Unknown, "attempt-interrupted");
        }

        return Transition(EmailStatus.Claimed, null, now.AddMinutes(1));
    }

    public DeliveryProgress BeginAttempt(DateTimeOffset now)
    {
        if (Status != EmailStatus.Claimed || DueAt <= now)
        {
            throw new InvalidOperationException("No active claim.");
        }

        return Transition(EmailStatus.Dispatching, null, now.AddMinutes(1)) with { RetryCount = RetryCount + 1, AttemptedAt = now };
    }

    // Only the worker that has not yet called the transport can undo its own reservation.
    public DeliveryProgress PauseBeforeSend(DateTimeOffset now)
    {
        if (Status != EmailStatus.Dispatching)
        {
            throw new InvalidOperationException("No dispatch reservation.");
        }
        return Transition(EmailStatus.Pending, "dispatch-paused", now) with { RetryCount = RetryCount - 1 };
    }

    public DeliveryProgress Complete(EmailStatus outcome, DateTimeOffset now, string? reason, TimeSpan? retryAfter = null)
    {
        if (Status is not (EmailStatus.Claimed or EmailStatus.Dispatching) ||
            (Status == EmailStatus.Claimed && outcome is not (EmailStatus.Suppressed or EmailStatus.Blocked or EmailStatus.Failed)) ||
            outcome is EmailStatus.Sent or EmailStatus.Claimed or EmailStatus.Dispatching)
        {
            throw new InvalidOperationException("Invalid delivery transition.");
        }

        if (outcome == EmailStatus.Pending)
        {
            TimeSpan delay = TimeSpan.FromSeconds(RetryCount == 1 ? 30 : 120);
            if (retryAfter > delay)
            {
                delay = retryAfter.Value;
            }

            if (RetryCount < 3 && delay <= TimeSpan.FromHours(1) && (ExpiresAt is null || now + delay < ExpiresAt))
            {
                return Transition(EmailStatus.Pending, reason, now + delay);
            }

            return Transition(EmailStatus.Failed, "retry-limit");
        }

        return Transition(outcome, reason);
    }

    private DeliveryProgress Transition(EmailStatus status, string? reason, DateTimeOffset? dueAt = null) =>
        this with { Status = status, DueAt = dueAt, FailureReason = reason };
}
