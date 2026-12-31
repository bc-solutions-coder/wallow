using Wallow.Notifications.Domain.Delivery;

namespace Wallow.Notifications.Domain.Channels.Email.Enums;

public enum EmailStatus
{
    Pending = DeliveryStatus.Pending,
    Sent = DeliveryStatus.Sent,
    Failed = DeliveryStatus.Failed,
    Claimed = DeliveryStatus.Claimed,
    Dispatching = DeliveryStatus.Dispatching,
    Accepted = DeliveryStatus.Accepted,
    Suppressed = DeliveryStatus.Suppressed,
    Blocked = DeliveryStatus.Blocked,
    Unknown = DeliveryStatus.Unknown
}
