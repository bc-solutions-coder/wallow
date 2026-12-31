using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.InApp.Interfaces;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Services;

public sealed partial class SseNotificationService(
    ISseDispatcher dispatcher,
    ITenantContext tenantContext,
    TimeProvider timeProvider,
    ILogger<SseNotificationService> logger) : INotificationService
{
    public async Task SendToUserAsync(
        Guid userId,
        string title,
        string message,
        string type,
        string? actionUrl = null,
        CancellationToken cancellationToken = default)
    {
        if (!tenantContext.IsResolved)
        {
            return;
        }

        object payload = new
        {
            Title = title,
            Message = message,
            Type = type,
            ActionUrl = actionUrl,
            CreatedAt = timeProvider.GetUtcNow().UtcDateTime
        };

        RealtimeEnvelope envelope = RealtimeEnvelope.Create("Notifications", "NotificationCreated", payload) with
        {
            TargetUserId = userId.ToString(),
            RequiredPermission = PermissionType.NotificationRead
        };
        await dispatcher.SendToTenantAsync(tenantContext.TenantId.Value, envelope, cancellationToken);

        LogSentToUser(logger, userId, title);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Sent SSE notification to user {UserId}: {Title}")]
    private static partial void LogSentToUser(ILogger logger, Guid userId, string title);
}
