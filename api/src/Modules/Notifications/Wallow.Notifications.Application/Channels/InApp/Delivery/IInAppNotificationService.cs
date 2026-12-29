namespace Wallow.Notifications.Application.Channels.InApp.Delivery;

public interface IInAppNotificationService
{
    Task SendAsync(InAppNotification request, CancellationToken cancellationToken);
}
