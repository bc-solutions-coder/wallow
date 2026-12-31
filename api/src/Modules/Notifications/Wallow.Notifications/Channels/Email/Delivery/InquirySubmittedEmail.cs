using System.Net;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Application.Channels.Email.Delivery;

public sealed record InquirySubmittedEmail(Guid TenantId, Guid EventId, Guid InquiryId)
{
    public const string Purpose = "InquirySubmitted";
    public const string SenderProfile = "inquiries";

    public static ManagedEmail Create(InquirySubmittedEvent message) =>
        new(Wallow.Shared.Kernel.Identity.TenantId.Create(message.TenantId), message.EventId, message.OccurredAt,
            Purpose, SenderProfile, EmailPolicy.Required, null,
            string.IsNullOrWhiteSpace(message.AdminEmail) ? [] : [new EmailDestination(message.AdminEmail)],
            "New Inquiry",
            $"<p>New inquiry about {WebUtility.HtmlEncode(message.ProjectType)} from " +
            $"{WebUtility.HtmlEncode(message.Name)} ({WebUtility.HtmlEncode(message.Email)}).</p>" +
            $"<p>{WebUtility.HtmlEncode(message.Message)}</p>",
            InquirySubmitted: new(message.TenantId, message.EventId, message.InquiryId));
}
