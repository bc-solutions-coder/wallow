using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class OrganizationMemberRemovedNotificationHandler
{
    public static async Task Handle(
        OrganizationMemberRemovedEvent message,
        IEmailDeliveryService delivery,
        CancellationToken cancellationToken)
    {
        EmailDelivery request = new(
            To: message.Email,
            From: null,
            Subject: "You have been removed from an organization",
            Body: $"Your access to organization {message.OrganizationId} has been revoked. If you believe this was done in error, please contact your organization administrator.");

        await delivery.SendAsync(request, cancellationToken);
    }
}
