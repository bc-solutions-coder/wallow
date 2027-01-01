using JetBrains.Annotations;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Channels.Push.Events;
using Wallow.Notifications.Domain.Channels.Push.Identity;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Domain.Channels.Push.Entities;

public sealed class PushMessage : AggregateRoot<PushMessageId>, ITenantScoped
{
    public TenantId TenantId { get; init; }
    public UserId RecipientId { get; private set; }
    // EF reads and writes the three backing fields directly. The delivery view
    // exists only in memory and cannot replace the ciphertext on a status update.
    private string _title = null!;
    private string _body = null!;
    private string? _clickPath;
    private (string Title, string Body, string? ClickPath)? _delivery;
    public string Title => _delivery?.Title ?? _title;
    public string Body => _delivery?.Body ?? _body;
    public string? ClickPath => _delivery?.ClickPath ?? _clickPath;
    public PushStatus Status { get; private set; }
    public string? FailureReason { get; private set; }
    public int RetryCount { get; private set; }

    // ReSharper disable once UnusedMember.Local
    private PushMessage() { } // EF Core

    private PushMessage(
        TenantId tenantId,
        UserId recipientId,
        string title,
        string body,
        TimeProvider timeProvider)
        : base(PushMessageId.New())
    {
        TenantId = tenantId;
        RecipientId = recipientId;
        _title = title;
        _body = body;
        Status = PushStatus.Pending;
        RetryCount = 0;
        SetCreated(timeProvider.GetUtcNow());
    }

    public static PushMessage Create(
        TenantId tenantId,
        UserId recipientId,
        string title,
        string body,
        TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);

        return new PushMessage(tenantId, recipientId, title, body, timeProvider);
    }

    public void SetClickPath(string? clickPath)
    {
        _clickPath = clickPath;
    }

    internal void ProtectContent(string ciphertext)
    {
        _title = "[protected]";
        _body = ciphertext;
        _clickPath = null;
    }

    internal void EraseContent()
    {
        _delivery = null;
        _title = "[redacted]";
        _body = "[redacted]";
        _clickPath = null;
        if (FailureReason is not null and not "restore-quarantine" and not "provider-suppressed" and not "delivery-unknown")
        {
            FailureReason = "delivery-failed";
        }
    }

    internal void RevealContent(string title, string body, string? clickPath)
    {
        _delivery = (title, body, clickPath);
    }

    public void MarkAccepted(TimeProvider timeProvider)
    {
        Status = PushStatus.Accepted;
        SetUpdated(timeProvider.GetUtcNow());
        RaiseDomainEvent(new PushMessageSentDomainEvent(Id));
    }

    public void MarkFailed(string reason, TimeProvider timeProvider)
    {
        Status = PushStatus.Failed;
        // A legacy receipt can span several devices. A later failure or
        // suppression cannot resolve an earlier ambiguous submission.
        if (FailureReason != "delivery-unknown")
        {
            FailureReason = reason;
        }
        RetryCount++;
        SetUpdated(timeProvider.GetUtcNow());

        RaiseDomainEvent(new PushMessageFailedDomainEvent(Id, reason));
    }

    [UsedImplicitly]
    public void ResetForRetry(TimeProvider timeProvider)
    {
        Status = PushStatus.Pending;
        FailureReason = null;
        SetUpdated(timeProvider.GetUtcNow());
    }

    public bool CanRetry(int maxRetries = 3) => RetryCount < maxRetries;
}
