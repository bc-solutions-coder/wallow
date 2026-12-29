using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Configuration;

namespace Wallow.Notifications.Application.EventHandlers;

public static class EmailVerifiedNotificationHandler
{
    public static async Task Handle(
        EmailVerifiedEvent message,
        IEmailDeliveryService delivery,
        IEmailTemplateService emailTemplateService,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        string appUrl = configuration["AppUrl"]
                        ?? configuration["AuthUrl"]
                        ?? new ServiceUrlsOptions().AuthUrl;

        string appName = configuration["Branding:AppName"] ?? "Wallow";

        string body = await emailTemplateService.RenderAsync("welcomeemail", new
        {
            message.FirstName,
            message.LastName,
            message.Email,
            AppUrl = appUrl
        }, cancellationToken);

        EmailDelivery request = new(
            To: message.Email,
            From: null,
            Subject: $"Welcome to {appName}",
            Body: body);

        await delivery.SendAsync(request, cancellationToken);
    }
}
