using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Configuration;

namespace Wallow.Notifications.Application.EventHandlers;

public static class InvitationCreatedNotificationHandler
{
    public static async Task Handle(
        InvitationCreatedEvent message,
        IEmailTemplateService templateService,
        IEmailDeliveryService delivery,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        string authUrl = configuration["ServiceUrls:AuthUrl"]
                        ?? configuration["AuthUrl"]
                        ?? new ServiceUrlsOptions().AuthUrl;

        string invitationUrl = $"{authUrl.TrimEnd('/')}/invitation?token={Uri.EscapeDataString(message.Token)}";

        string body = await templateService.RenderAsync("invitation", new
        {
            message.Email,
            InvitationUrl = invitationUrl,
            message.ExpiresAt
        }, cancellationToken);

        EmailDelivery request = new(
            To: message.Email,
            From: null,
            Subject: "You've Been Invited to Join an Organization",
            Body: body);

        await delivery.SendAsync(request, cancellationToken);
    }
}
