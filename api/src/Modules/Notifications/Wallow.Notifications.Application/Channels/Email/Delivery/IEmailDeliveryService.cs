namespace Wallow.Notifications.Application.Channels.Email.Delivery;

public interface IEmailDeliveryService
{
    Task<EmailSubmission> EnqueueAsync(ManagedEmail request, CancellationToken cancellationToken);
    Task SendAsync(EmailDelivery request, CancellationToken cancellationToken);
}
