using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class PasswordResetNotificationHandler
{
    public static async Task Handle(
        PasswordResetRequestedEvent message,
        IEmailDeliveryService delivery,
        IEmailTemplateService templateService,
        CancellationToken cancellationToken)
    {
        string body = await templateService.RenderAsync("passwordreset", new
        {
            message.ResetUrl,
            message.Email
        }, cancellationToken);

        EmailDelivery request = new(
            To: message.Email,
            From: null,
            Subject: "Password Reset Request",
            Body: body);

        await delivery.SendAsync(request, cancellationToken);
    }
}
