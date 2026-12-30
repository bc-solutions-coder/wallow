using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class OrganizationDeletedNotificationHandler
{
    /// <summary>
    /// Uses admin addresses captured before deletion because memberships no longer exist.
    /// An empty recipient list is valid. Links to the organizations list, not the deleted page.
    /// </summary>
    public static async Task Handle(
        OrganizationDeletedEvent message,
        IEmailTemplateService templateService,
        IEmailDeliveryService delivery,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        if (message.RecipientEmails.Count == 0)
        {
            return;
        }

        string body = await templateService.RenderAsync("organizationdeleted", new
        {
            message.OrganizationName,
            DashboardUrl = PlatformSuspensionEmails.DashboardUrl(configuration)
        }, cancellationToken);

        await PlatformSuspensionEmails.SendAsync(
            delivery,
            message.RecipientEmails,
            $"{message.OrganizationName} has been deleted",
            body,
            cancellationToken);
    }
}
