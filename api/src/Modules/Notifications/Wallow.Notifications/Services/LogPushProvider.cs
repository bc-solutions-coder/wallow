using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push.Entities;

namespace Wallow.Notifications.Infrastructure.Services;

public sealed partial class LogPushProvider(ILogger<LogPushProvider> logger) : IPushProvider
{
    public Task<PushDeliveryResult> SendAsync(PushMessage message, string deviceToken, CancellationToken cancellationToken = default)
    {
        LogPushSuppressed(logger);
        return Task.FromResult(new PushDeliveryResult(false, "push-suppressed", Suppressed: true));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Push suppressed by the legacy log provider.")]
    private static partial void LogPushSuppressed(ILogger logger);
}
