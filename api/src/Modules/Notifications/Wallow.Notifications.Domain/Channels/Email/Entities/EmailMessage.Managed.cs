using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Channels.Email.Identity;
using Wallow.Notifications.Domain.Channels.Email.ValueObjects;

namespace Wallow.Notifications.Domain.Channels.Email.Entities;

public sealed partial class EmailMessage
{
    // A null operation identifies legacy SMTP work. For managed work the exact mailbox and
    // policy context are protected together. No plaintext lookup address is stored in To.
    public Guid? OperationId { get; private init; }
    public string? DestinationKey { get; private init; }
    public string? ProtectedRecipient { get; private init; }
    public string? RouteRevision { get; private init; }
    public DateTimeOffset? ExpiresAt { get; private init; }
    public DateTimeOffset? DueAt { get; private set; }
    public DateTimeOffset? AttemptedAt { get; private set; }
    public Guid? Version { get; private set; }

    public static EmailMessage Queue(EmailOperation operation, string destinationKey,
        string protectedRecipient, string revision, EmailContent content, DateTimeOffset? expiresAt,
        DateTimeOffset now, string? suppression)
    {
        EmailMessage message = new()
        {
            Id = EmailMessageId.New(),
            TenantId = operation.TenantId,
            OperationId = operation.Id,
            DestinationKey = destinationKey,
            ProtectedRecipient = protectedRecipient,
            RouteRevision = revision,
            Content = content,
            ExpiresAt = expiresAt?.ToUniversalTime(),
            Version = Guid.NewGuid(),
            Status = suppression is null ? EmailStatus.Pending : EmailStatus.Suppressed,
            FailureReason = suppression,
            DueAt = suppression is null ? now : null
        };
        message.SetCreated(now);
        return message;
    }

    // DueAt doubles as the lease deadline while work is owned by a worker.
    public void Claim(DateTimeOffset now)
    {
        if (OperationId is null || DueAt is null || DueAt > now ||
            Status is not (EmailStatus.Pending or EmailStatus.Claimed or EmailStatus.Dispatching))
        {
            throw new InvalidOperationException("Message is not due.");
        }

        if (Status == EmailStatus.Dispatching)
        {
            Transition(EmailStatus.Unknown, now, "attempt-interrupted");
            return;
        }

        Transition(EmailStatus.Claimed, now, null, now.AddMinutes(1));
    }

    public void BeginAttempt(DateTimeOffset now)
    {
        if (Status != EmailStatus.Claimed || DueAt <= now)
        {
            throw new InvalidOperationException("No active claim.");
        }

        RetryCount++;
        AttemptedAt = now;
        Transition(EmailStatus.Dispatching, now, null, now.AddMinutes(1));
    }

    // Only the worker that has not yet called the transport can undo its own reservation.
    public void PauseBeforeSend(DateTimeOffset now)
    {
        if (Status != EmailStatus.Dispatching)
        {
            throw new InvalidOperationException("No dispatch reservation.");
        }
        RetryCount--;
        Transition(EmailStatus.Pending, now, "dispatch-paused", now);
    }

    public void Complete(EmailStatus outcome, DateTimeOffset now, string? reason, TimeSpan? retryAfter = null)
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
                Transition(EmailStatus.Pending, now, reason, now + delay);
                return;
            }

            Transition(EmailStatus.Failed, now, "retry-limit");
            return;
        }

        Transition(outcome, now, reason);
    }

    private void Transition(EmailStatus status, DateTimeOffset now, string? reason, DateTimeOffset? dueAt = null)
    {
        Status = status;
        DueAt = dueAt;
        FailureReason = reason;
        Version = Guid.NewGuid();
        SetUpdated(now);
    }
}
