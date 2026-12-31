using Microsoft.Extensions.Configuration;
using Wallow.Notifications.Application.Channels.Sms.Delivery;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static class UserRegisteredNotificationHandler
{
    public static async Task Handle(
        UserRegisteredEvent message,
        ISmsDeliveryService delivery,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(message.PhoneNumber))
        {
            string appName = configuration["Branding:AppName"] ?? "Wallow";

            SmsDelivery request = new(
                To: message.PhoneNumber,
                Body: $"Welcome to {appName}, {message.FirstName}! Your account is ready.");

            await delivery.SendAsync(request, cancellationToken);
        }
    }
}
