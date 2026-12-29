using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class InquiryStatusChangedNotificationHandler
{
    public static async Task Handle(
        InquiryStatusChangedEvent message,
        IEmailDeliveryService delivery,
        CancellationToken cancellationToken)
    {
        EmailDelivery request = new(
            To: message.SubmitterEmail,
            From: null,
            Subject: $"Inquiry {message.InquiryId} Status Changed",
            Body: $"Your inquiry {message.InquiryId} status has changed from {message.OldStatus} to {message.NewStatus}.");

        await delivery.SendAsync(request, cancellationToken);
    }
}
