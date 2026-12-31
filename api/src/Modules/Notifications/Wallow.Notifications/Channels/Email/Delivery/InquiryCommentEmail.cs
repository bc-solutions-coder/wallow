using System.Net;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Application.Channels.Email.Delivery;

public sealed record InquiryCommentEmail(Guid TenantId, Guid TransitionId, Guid InquiryId)
{
    public const string Purpose = "InquiryCommentAdded";
    public const string SenderProfile = "inquiries";
    public const string NotificationType = "InquiryComment";

    public static ManagedEmail Create(InquiryCommentAddedEvent message)
    {
        if (message.IsInternal || string.IsNullOrWhiteSpace(message.SubmitterEmail))
        {
            throw new InvalidOperationException("Only public comments with an original recipient can be emailed.");
        }
        UserId? user = message.SubmitterUserId is { } id ? UserId.Create(id) : null;
        return new ManagedEmail(
            Wallow.Shared.Kernel.Identity.TenantId.Create(message.TenantId), message.EventId, message.OccurredAt,
            Purpose, SenderProfile, user is null ? EmailPolicy.Guest : EmailPolicy.Preference,
            user is null ? null : NotificationType, [new EmailDestination(message.SubmitterEmail, user)],
            "New Comment on Your Inquiry",
            $"<p>Hello {WebUtility.HtmlEncode(message.SubmitterName)},</p>" +
            $"<p>{WebUtility.HtmlEncode(message.AuthorName)} replied to your inquiry about {WebUtility.HtmlEncode(message.InquirySubject)}.</p>" +
            $"<p>{WebUtility.HtmlEncode(message.CommentContent)}</p>",
            InquiryComment: new(message.TenantId, message.EventId, message.InquiryId));
    }
}
