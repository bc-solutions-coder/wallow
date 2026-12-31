namespace Wallow.Notifications.Domain.Channels.Email.Enums;

public enum EmailStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2,
    Claimed = 3,
    Dispatching = 4,
    Accepted = 5,
    Suppressed = 6,
    Blocked = 7,
    Unknown = 8
}
