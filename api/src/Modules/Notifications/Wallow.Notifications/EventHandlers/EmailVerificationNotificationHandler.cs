using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class EmailVerificationNotificationHandler
{
    public static async Task Handle(
        EmailVerificationRequestedEvent message,
        IEmailTemplateService templateService,
        IEmailDeliveryService delivery,
        CancellationToken cancellationToken)
    {
        string body = await templateService.RenderAsync("emailverification", new
        {
            message.FirstName,
            message.VerifyUrl
        }, cancellationToken);

        EmailDelivery request = new(
            To: message.Email,
            From: null,
            Subject: "Verify your email address",
            Body: body);

        await delivery.SendAsync(request, cancellationToken);
    }
}
