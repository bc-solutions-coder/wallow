using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Channels.Email.Events;
using Wallow.Notifications.Domain.Channels.Email.Identity;
using Wallow.Notifications.Domain.Channels.Email.ValueObjects;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Domain.Channels.Email.Entities;

public sealed partial class EmailMessage : AggregateRoot<EmailMessageId>, ITenantScoped
{
    public TenantId TenantId { get; init; }
    public EmailAddress? To { get; private set; }
    public EmailAddress? From { get; private set; }
    public EmailContent Content { get; private set; } = null!;
    public EmailStatus Status { get; private set; }
    public DateTime? SentAt { get; private set; }
    public string? FailureReason { get; private set; }
    public int RetryCount { get; private set; }

    // ReSharper disable once UnusedMember.Local
    private EmailMessage() { } // EF Core

    private EmailMessage(
        TenantId tenantId,
        EmailAddress to,
        EmailAddress? from,
        EmailContent content,
        TimeProvider timeProvider)
        : base(EmailMessageId.New())
    {
        TenantId = tenantId;
        To = to;
        From = from;
        Content = content;
        Status = EmailStatus.Pending;
        RetryCount = 0;
        SetCreated(timeProvider.GetUtcNow());
    }

    public static EmailMessage Create(
        TenantId tenantId,
        EmailAddress to,
        EmailAddress? from,
        EmailContent content,
        TimeProvider timeProvider)
    {
        return new EmailMessage(tenantId, to, from, content, timeProvider);
    }

    internal void ProtectLegacy(string ciphertext)
    {
        if (OperationId is not null || To is null)
        {
            throw new InvalidOperationException("Expected an unsealed SMTP message.");
        }
        ProtectedRecipient = Status == EmailStatus.Sent || !CanRetry() ? null : ciphertext;
        To = null;
        From = null;
        Content = EmailContent.Redacted();
    }

    public void MarkAsSent(TimeProvider timeProvider)
    {
        Status = EmailStatus.Sent;
        ProtectedRecipient = null;
        SentAt = timeProvider.GetUtcNow().UtcDateTime;
        SetUpdated(timeProvider.GetUtcNow());

        RaiseDomainEvent(new EmailSentDomainEvent(
            Id.Value,
            To?.Value ?? "[redacted]",
            Content.Subject));
    }

    public void MarkAsFailed(string reason, TimeProvider timeProvider)
    {
        Status = EmailStatus.Failed;
        FailureReason = reason;
        RetryCount++;
        if (!CanRetry())
        {
            ProtectedRecipient = null;
        }
        SetUpdated(timeProvider.GetUtcNow());

        RaiseDomainEvent(new EmailFailedDomainEvent(
            Id.Value,
            To?.Value ?? "[redacted]",
            reason,
            RetryCount));
    }

    public void ResetForRetry(TimeProvider timeProvider)
    {
        Status = EmailStatus.Pending;
        FailureReason = null;
        SetUpdated(timeProvider.GetUtcNow());
    }

    public bool CanRetry(int maxRetries = 3) => OperationId is null && RetryCount < maxRetries;
}
