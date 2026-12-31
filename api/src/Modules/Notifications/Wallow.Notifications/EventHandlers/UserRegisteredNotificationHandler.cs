using Wallow.Notifications.Application.Channels.Sms.Delivery;
using Wallow.Shared.Contracts.Identity.Events;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.Transports.Local;

namespace Wallow.Notifications.Application.EventHandlers;

public sealed class UserRegisteredNotificationHandler : IConfigureLocalQueue
{
    public static void Configure(LocalQueueConfiguration configuration) => configuration.UseDurableInbox();

    public static Task Handle(UserRegisteredEvent message, Envelope envelope, IWelcomeSmsQueue queue, CancellationToken cancellationToken)
    {
        Guid? tenant = envelope.Headers.TryGetValue("X-Tenant-Id", out string? header) && Guid.TryParse(header, out Guid id) ? id : null;
        return queue.ReceiveAsync(message, tenant, cancellationToken);
    }
}
