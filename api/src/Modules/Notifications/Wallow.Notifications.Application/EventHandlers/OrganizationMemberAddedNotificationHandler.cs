using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Configuration;

namespace Wallow.Notifications.Application.EventHandlers;

public static class OrganizationMemberAddedNotificationHandler
{
    public static async Task Handle(
        OrganizationMemberAddedEvent message,
        IEmailTemplateService templateService,
        IEmailDeliveryService delivery,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        string appUrl = configuration["AppUrl"]
                        ?? configuration["AuthUrl"]
                        ?? new ServiceUrlsOptions().AuthUrl;

        string body = await templateService.RenderAsync("organizationmemberadded", new
        {
            AppUrl = appUrl
        }, cancellationToken);

        EmailDelivery request = new(
            To: message.Email,
            From: null,
            Subject: "You've Been Added to an Organization",
            Body: body);

        await delivery.SendAsync(request, cancellationToken);
    }
}
