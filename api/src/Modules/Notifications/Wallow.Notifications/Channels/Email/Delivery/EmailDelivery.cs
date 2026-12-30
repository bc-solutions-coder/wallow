using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Application.Channels.Email.Delivery;

public sealed record EmailDelivery(
    string To,
    string? From,
    string Subject,
    string Body,
    UserId? UserId = null,
    string? NotificationType = null);
