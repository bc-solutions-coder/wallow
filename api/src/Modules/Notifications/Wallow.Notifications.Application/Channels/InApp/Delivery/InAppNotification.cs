using Wallow.Notifications.Domain.Enums;

namespace Wallow.Notifications.Application.Channels.InApp.Delivery;

public sealed record InAppNotification(
    Guid UserId,
    NotificationType Type,
    string Title,
    string Message,
    string? ActionUrl = null,
    string? SourceModule = null,
    Guid? SourceEventId = null);
