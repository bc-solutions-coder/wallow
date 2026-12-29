using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class ClientPlatformSuspendedNotificationHandler
{
    /// <summary>
    /// Sends one email per recipient with the operator's suspension reason.
    /// An empty recipient list is valid. Reinstatement has no email handler.
    /// </summary>
    public static async Task Handle(
        ClientSuspendedByPlatformEvent message,
        IEmailTemplateService templateService,
        IEmailDeliveryService delivery,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        if (message.RecipientEmails.Count == 0)
        {
            return;
        }

        string body = await templateService.RenderAsync("clientplatformsuspended", new
        {
            message.ClientName,
            message.OrganizationName,
            message.Reason,
            OrganizationUrl = PlatformSuspensionEmails.OrganizationUrl(configuration, message.OrganizationId)
        }, cancellationToken);

        await PlatformSuspensionEmails.SendAsync(
            delivery,
            message.RecipientEmails,
            $"{message.ClientName} has been suspended by the platform",
            body,
            cancellationToken);
    }
}
