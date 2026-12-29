using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class PasswordChangedNotificationHandler
{
    public static async Task Handle(
        PasswordChangedEvent message,
        IEmailDeliveryService delivery,
        IEmailTemplateService templateService,
        CancellationToken cancellationToken)
    {
        string body = await templateService.RenderAsync("passwordchanged", new
        {
            message.Email,
            message.FirstName
        }, cancellationToken);

        EmailDelivery request = new(
            To: message.Email,
            From: null,
            Subject: "Your Password Has Been Changed",
            Body: body);

        await delivery.SendAsync(request, cancellationToken);
    }
}
