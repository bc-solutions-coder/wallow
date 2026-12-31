using Wallow.Notifications.Application.Channels.InApp.Delivery;
using Wallow.Notifications.Domain.Enums;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class InquirySubmittedInAppHandler
{
    public static async Task Handle(
        InquirySubmittedEvent message,
        IInAppNotificationService delivery,
        CancellationToken cancellationToken)
    {
        if (message.AdminUserIds.Count == 0)
        {
            return;
        }

        foreach (Guid adminId in message.AdminUserIds)
        {
            InAppNotification request = new(
                UserId: adminId,
                Type: NotificationType.InquirySubmitted,
                Title: $"New Inquiry: {message.ProjectType}",
                Message: $"From {message.Name} ({message.Email})",
                SourceEventId: message.EventId);

            await delivery.SendAsync(request, cancellationToken);
        }
    }
}
