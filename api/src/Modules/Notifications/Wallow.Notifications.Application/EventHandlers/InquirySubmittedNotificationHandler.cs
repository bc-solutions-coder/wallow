using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class InquirySubmittedNotificationHandler
{
    public static async Task Handle(
        InquirySubmittedEvent message,
        IEmailDeliveryService delivery,
        CancellationToken cancellationToken)
    {
        EmailDelivery request = new(
            To: message.AdminEmail,
            From: null,
            Subject: $"New Inquiry: {message.ProjectType}",
            Body: $"New inquiry from {message.Name} ({message.Email}): {message.Message}");

        await delivery.SendAsync(request, cancellationToken);
    }
}
