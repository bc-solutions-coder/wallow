using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class OrganizationCreatedNotificationHandler
{
    public static async Task Handle(
        OrganizationCreatedEvent message,
        IEmailDeliveryService delivery,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message.CreatorEmail))
        {
            return;
        }

        EmailDelivery request = new(
            To: message.CreatorEmail,
            From: null,
            Subject: $"Welcome to {message.Name}",
            Body: $"Your organization '{message.Name}' has been successfully created. You can now start configuring your workspace and inviting team members.");

        await delivery.SendAsync(request, cancellationToken);
    }
}
