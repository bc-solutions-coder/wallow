using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Application.Channels.Email.Delivery;

/// <summary>The submitted mailbox is fixed. An account link can only veto delivery.</summary>
public sealed record InquiryStatusEmail(Guid TenantId, Guid TransitionId, Guid InquiryId)
{
    public const string Purpose = "InquiryStatusChanged";
    public const string SenderProfile = "inquiries";

    public static ManagedEmail Create(InquiryStatusChangedEvent message)
    {
        UserId? user = message.SubmitterId is null ? null : UserId.Create(Guid.Parse(message.SubmitterId));
        return new ManagedEmail(
            Wallow.Shared.Kernel.Identity.TenantId.Create(message.TenantId), message.EventId, message.ChangedAt,
            Purpose, SenderProfile, user is null ? EmailPolicy.Guest : EmailPolicy.Preference,
            user is null ? null : Purpose, [new EmailDestination(message.SubmitterEmail, user)],
            $"Inquiry {message.InquiryId} Status Changed",
            $"<p>Your inquiry {message.InquiryId} status has changed from {message.OldStatus} to {message.NewStatus}.</p>",
            InquiryStatus: new(message.TenantId, message.EventId, message.InquiryId));
    }
}
