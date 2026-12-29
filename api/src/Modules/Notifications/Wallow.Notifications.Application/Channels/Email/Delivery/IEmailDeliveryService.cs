namespace Wallow.Notifications.Application.Channels.Email.Delivery;

public interface IEmailDeliveryService
{
    Task SendAsync(EmailDelivery request, CancellationToken cancellationToken);
}
