using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Configuration;

namespace Wallow.Notifications.Application.EventHandlers;

public static class AccessRequestedNotificationHandler
{
    /// <summary>
    /// Sends one email per recipient; an empty recipient list is valid.
    /// Identity saves the pending membership before publishing, so email is not the request record.
    /// </summary>
    public static async Task Handle(
        AccessRequestedEvent message,
        IEmailTemplateService templateService,
        IEmailDeliveryService delivery,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        if (message.RecipientEmails.Count == 0)
        {
            return;
        }

        string webUrl = configuration["ServiceUrls:WebUrl"]
                        ?? configuration["WebUrl"]
                        ?? new ServiceUrlsOptions().WebUrl;

        string reviewUrl = $"{webUrl.TrimEnd('/')}/dashboard/organizations/{message.TenantId}";

        string body = await templateService.RenderAsync("accessrequest", new
        {
            message.OrganizationName,
            message.RequesterName,
            message.RequesterEmail,
            ReviewUrl = reviewUrl
        }, cancellationToken);

        foreach (string recipient in message.RecipientEmails)
        {
            EmailDelivery request = new(
                To: recipient,
                From: null,
                Subject: $"Access request for {message.OrganizationName}",
                Body: body);

            await delivery.SendAsync(request, cancellationToken);
        }
    }
}
