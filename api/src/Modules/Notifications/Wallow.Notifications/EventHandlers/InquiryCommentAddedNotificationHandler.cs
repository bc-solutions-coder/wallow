using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Domain.Enums;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Application.EventHandlers;

public static class InquiryCommentAddedNotificationHandler
{
    public static async Task Handle(
        InquiryCommentAddedEvent message,
        ITenantContext tenantContext,
        IEmailTemplateService templateService,
        IEmailDeliveryService delivery,
        CancellationToken cancellationToken)
    {
        if (message.IsInternal || !tenantContext.IsResolved || tenantContext.TenantId.Value != message.TenantId)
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
            Body: body,
            UserId: message.SubmitterUserId is { } userId ? UserId.Create(userId) : null,
            NotificationType: nameof(NotificationType.InquiryComment));

        await delivery.SendAsync(request, cancellationToken);
    }
}
