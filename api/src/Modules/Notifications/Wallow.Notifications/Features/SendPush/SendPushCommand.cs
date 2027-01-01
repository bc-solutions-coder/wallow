using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Application.Channels.Push.Commands.SendPush;

public sealed record SendPushCommand(
    UserId RecipientId,
    TenantId TenantId,
    string Title,
    string Body,
    string NotificationType,
    string? ClickPath = null)
{
    public Guid OperationId { get; init; } = Guid.NewGuid();
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public bool Managed { get; init; }
}
