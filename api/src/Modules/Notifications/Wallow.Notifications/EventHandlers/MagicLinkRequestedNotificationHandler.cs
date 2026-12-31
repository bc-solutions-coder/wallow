using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Shared.Contracts.Identity.Events;
using Wolverine.Configuration;
using Wolverine.Transports.Local;

namespace Wallow.Notifications.Application.EventHandlers;

public sealed class MagicLinkRequestedNotificationHandler : IConfigureLocalQueue
{
    public static void Configure(LocalQueueConfiguration configuration) => configuration.UseDurableInbox();

    public static Task Handle(MagicLinkRequestedEvent message, IIdentityMailDelivery delivery, CancellationToken cancellationToken) =>
        delivery.ReceiveAsync(message, cancellationToken);
}
