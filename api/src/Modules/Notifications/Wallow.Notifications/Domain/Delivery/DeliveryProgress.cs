namespace Wallow.Notifications.Domain.Delivery;

/// <summary>Tenant and platform stores use identical leases and retry decisions.</summary>
internal readonly record struct DeliveryProgress(DeliveryStatus Status, DateTimeOffset? DueAt,
    DateTimeOffset? ExpiresAt, int RetryCount, DateTimeOffset? AttemptedAt, string? FailureReason)
{
    // DueAt doubles as the lease deadline while work is owned by a worker.
    public DeliveryProgress Claim(DateTimeOffset now)
    {
        if (DueAt is null || DueAt > now ||
            Status is not (DeliveryStatus.Pending or DeliveryStatus.Claimed or DeliveryStatus.Dispatching))
        {
            throw new InvalidOperationException("Message is not due.");
        }

        if (Status == DeliveryStatus.Dispatching)
        {
            return Transition(DeliveryStatus.Unknown, "attempt-interrupted");
        }

        return Transition(DeliveryStatus.Claimed, null, now.AddMinutes(1));
    }

    // Retention also runs during a dispatch pause. Never invalidate a live lease or
    // turn a lost acknowledgement into a provable non-send.
    public DeliveryProgress Expire(DateTimeOffset now)
    {
        if (ExpiresAt > now || DueAt is null || Status != DeliveryStatus.Pending && DueAt > now)
        {
            throw new InvalidOperationException("Delivery is not expired or still has an active lease.");
        }
        return Status == DeliveryStatus.Dispatching
            ? Transition(DeliveryStatus.Unknown, "attempt-interrupted")
            : Transition(DeliveryStatus.Suppressed, "expired");
    }

    public DeliveryProgress BeginAttempt(DateTimeOffset now)
    {
        if (Status != DeliveryStatus.Claimed || DueAt <= now)
        {
            throw new InvalidOperationException("No active claim.");
        }

        return Transition(DeliveryStatus.Dispatching, null, now.AddMinutes(1)) with { RetryCount = RetryCount + 1, AttemptedAt = now };
    }

    // Only the worker that has not yet called the transport can undo its own reservation.
    public DeliveryProgress PauseBeforeSend(DateTimeOffset now)
    {
        if (Status != DeliveryStatus.Dispatching)
        {
            throw new InvalidOperationException("No dispatch reservation.");
        }
        return Transition(DeliveryStatus.Pending, "dispatch-paused", now) with { RetryCount = RetryCount - 1 };
    }

    public DeliveryProgress Complete(DeliveryStatus outcome, DateTimeOffset now, string? reason, TimeSpan? retryAfter = null,
        TimeSpan? maxDelay = null)
    {
        if (Status is not (DeliveryStatus.Claimed or DeliveryStatus.Dispatching) ||
            (Status == DeliveryStatus.Claimed && outcome is not (DeliveryStatus.Suppressed or DeliveryStatus.Blocked or DeliveryStatus.Failed)) ||
            outcome is DeliveryStatus.Sent or DeliveryStatus.Claimed or DeliveryStatus.Dispatching)
        {
            throw new InvalidOperationException("Invalid delivery transition.");
        }

        if (outcome == DeliveryStatus.Pending)
        {
            TimeSpan delay = TimeSpan.FromSeconds(RetryCount == 1 ? 30 : 120);
            if (retryAfter > delay)
            {
                delay = retryAfter.Value;
            }

            if (RetryCount < 3 && delay <= (maxDelay ?? TimeSpan.FromHours(1)) && (ExpiresAt is null || now + delay < ExpiresAt))
            {
                return Transition(DeliveryStatus.Pending, reason, now + delay);
            }

            return Transition(DeliveryStatus.Failed, "retry-limit");
        }

        return Transition(outcome, reason);
    }

    private DeliveryProgress Transition(DeliveryStatus status, string? reason, DateTimeOffset? dueAt = null) =>
        this with { Status = status, DueAt = dueAt, FailureReason = reason };
}
