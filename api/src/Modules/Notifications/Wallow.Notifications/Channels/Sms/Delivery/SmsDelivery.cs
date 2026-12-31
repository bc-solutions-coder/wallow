using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Application.Channels.Sms.Delivery;

public sealed record SmsDelivery(
    string To,
    string Body,
    string? From = null,
    UserId? UserId = null,
    string? NotificationType = null);
