using Wallow.Notifications.Application.Channels.InApp.Delivery;
using Wallow.Notifications.Domain.Enums;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wolverine;

namespace Wallow.Notifications.Application.EventHandlers;

public static class InquirySubmittedInAppHandler
{
    public static async Task Handle(
        InquirySubmittedEvent message,
        Envelope source,
        InquiryStatusAudience audience,
        IInAppNotificationService delivery,
        CancellationToken cancellationToken)
    {
        if (message.AdminUserIds is not { Count: > 0 } || !await audience.IsAuthorizedAsync(message, source, cancellationToken))
        {
            return;
        }

        foreach (Guid adminId in message.AdminUserIds.Distinct())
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
