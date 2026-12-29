namespace Wallow.Notifications.Application.Channels.Sms.Delivery;

public interface ISmsDeliveryService
{
    Task SendAsync(SmsDelivery request, CancellationToken cancellationToken);
}
