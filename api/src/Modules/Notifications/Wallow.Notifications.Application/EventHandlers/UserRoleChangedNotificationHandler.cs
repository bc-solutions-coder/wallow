using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class UserRoleChangedNotificationHandler
{
    public static async Task Handle(
        UserRoleChangedEvent message,
        IEmailDeliveryService delivery,
        CancellationToken cancellationToken)
    {
        EmailDelivery request = new(
            To: message.Email,
            From: null,
            Subject: "Your Role Has Been Updated",
            Body: $"Your role has been changed from {message.OldRole} to {message.NewRole}. If you did not expect this change, please contact your administrator.");

        await delivery.SendAsync(request, cancellationToken);
    }
}
