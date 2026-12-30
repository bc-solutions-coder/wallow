using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class InquiryCommentAddedNotificationHandler
{
    public static async Task Handle(
        InquiryCommentAddedEvent message,
        IEmailTemplateService templateService,
        IEmailDeliveryService delivery,
        CancellationToken cancellationToken)
    {
        if (message.IsInternal)
        {
            return;
        }

        string body = await templateService.RenderAsync("inquirycomment", new
        {
            message.SubmitterName,
            message.AuthorName,
            message.InquirySubject,
            message.CommentContent
        }, cancellationToken);

        EmailDelivery request = new(
            To: message.SubmitterEmail,
            From: null,
            Subject: "New Comment on Your Inquiry",
            Body: body);

        await delivery.SendAsync(request, cancellationToken);
    }
}
