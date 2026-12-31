using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Shared.Contracts.Identity.Events;
using Wolverine.Configuration;
using Wolverine.Transports.Local;

namespace Wallow.Notifications.Application.EventHandlers;

public sealed class OrganizationPlatformSuspendedNotificationHandler : IConfigureLocalQueue
{
    public static void Configure(LocalQueueConfiguration configuration) => configuration.UseDurableInbox();

    public static Task Handle(OrganizationSuspendedByPlatformEvent message, IIdentityMailDelivery delivery, CancellationToken cancellationToken) =>
        delivery.ReceiveAsync(message, cancellationToken);
}
