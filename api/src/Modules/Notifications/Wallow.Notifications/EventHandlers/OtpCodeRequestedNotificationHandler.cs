using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class OtpCodeRequestedNotificationHandler
{
    public static async Task Handle(
        OtpCodeRequestedEvent message,
        IEmailDeliveryService delivery,
        IEmailTemplateService emailTemplateService,
        CancellationToken cancellationToken)
    {
        string body = await emailTemplateService.RenderAsync("otpcode", new
        {
            message.Email,
            message.Code
        }, cancellationToken);

        EmailDelivery request = new(
            To: message.Email,
            From: null,
            Subject: "Your Login Code",
            Body: body);

        await delivery.SendAsync(request, cancellationToken);
    }
}
