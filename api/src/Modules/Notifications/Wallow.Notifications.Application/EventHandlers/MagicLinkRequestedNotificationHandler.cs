using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Configuration;

namespace Wallow.Notifications.Application.EventHandlers;

public static class MagicLinkRequestedNotificationHandler
{
    public static async Task Handle(
        MagicLinkRequestedEvent message,
        IEmailDeliveryService delivery,
        IEmailTemplateService emailTemplateService,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        string authUrl = configuration["ServiceUrls:AuthUrl"]
                        ?? configuration["AuthUrl"]
                        ?? new ServiceUrlsOptions().AuthUrl;

        string verifyUrl = $"{authUrl.TrimEnd('/')}/login?magicLinkToken={Uri.EscapeDataString(message.Token)}";

        if (!string.IsNullOrEmpty(message.ReturnUrl))
        {
            verifyUrl += $"&returnUrl={Uri.EscapeDataString(message.ReturnUrl)}";
        }

        if (!string.IsNullOrEmpty(message.ClientId))
        {
            verifyUrl += $"&client_id={Uri.EscapeDataString(message.ClientId)}";
        }

        string body = await emailTemplateService.RenderAsync("magiclink", new
        {
            message.Email,
            VerifyUrl = verifyUrl
        }, cancellationToken);

        EmailDelivery request = new(
            To: message.Email,
            From: null,
            Subject: "Your Magic Link",
            Body: body);

        await delivery.SendAsync(request, cancellationToken);
    }
}
