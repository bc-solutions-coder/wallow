using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Application.Channels.Email.Delivery;

public enum EmailPolicy { Unspecified, Guest, Preference, Required }

public sealed record EmailDestination(string Mailbox, UserId? UserId = null);

/// <summary>Use the original event ID and timestamp on every delivery of the same event.</summary>
public sealed record ManagedEmail(
    TenantId TenantId, Guid SourceId, DateTimeOffset OccurredAt, string Purpose,
    string SenderProfile, EmailPolicy Policy, string? NotificationType,
    IReadOnlyList<EmailDestination> Destinations, string Subject, string Html,
    DateTimeOffset? ExpiresAt = null, InquiryStatusEmail? InquiryStatus = null, InquiryCommentEmail? InquiryComment = null,
    Guid? IdentityOperationId = null, InquirySubmittedEmail? InquirySubmitted = null);

public enum SubmissionStatus { Disabled, Recorded, Duplicate, Invalid, Blocked, OutsideReplayWindow }

public sealed record EmailSubmission(SubmissionStatus Status, Guid? OperationId = null,
    IReadOnlyList<EmailStatus>? Destinations = null);

public interface IManagedEmailQueue
{
    Task<EmailSubmission> EnqueueAsync(ManagedEmail request, CancellationToken cancellationToken);
}
