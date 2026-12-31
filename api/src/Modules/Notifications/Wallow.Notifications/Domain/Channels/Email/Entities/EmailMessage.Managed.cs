using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Delivery;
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

    private DeliveryProgress Progress => OperationId is null
        ? throw new InvalidOperationException("Only managed mail can be claimed.")
        : new((DeliveryStatus)Status, DueAt, ExpiresAt, RetryCount, AttemptedAt, FailureReason);

    public void Claim(DateTimeOffset now) => Apply(Progress.Claim(now), now);
    public void BeginAttempt(DateTimeOffset now) => Apply(Progress.BeginAttempt(now), now);
    public void PauseBeforeSend(DateTimeOffset now) => Apply(Progress.PauseBeforeSend(now), now);

    public void Complete(EmailStatus outcome, DateTimeOffset now, string? reason, TimeSpan? retryAfter = null) =>
        Apply(Progress.Complete((DeliveryStatus)outcome, now, reason, retryAfter), now);

    private void Apply(DeliveryProgress progress, DateTimeOffset now)
    {
        Status = (EmailStatus)progress.Status;
        DueAt = progress.DueAt;
        RetryCount = progress.RetryCount;
        AttemptedAt = progress.AttemptedAt;
        FailureReason = progress.FailureReason;
        Version = Guid.NewGuid();
        SetUpdated(now);
    }
}
