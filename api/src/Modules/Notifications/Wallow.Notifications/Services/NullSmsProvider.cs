using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.Sms.Interfaces;

namespace Wallow.Notifications.Infrastructure.Services;

public sealed partial class NullSmsProvider(ILogger<NullSmsProvider> logger) : ISmsProvider
{
    public Task<SmsDeliveryResult> SendAsync(string to, string body, CancellationToken cancellationToken = default)
    {
        LogSmsSuppressed(logger);
        return Task.FromResult(new SmsDeliveryResult(false, null, "sms-suppressed", Suppressed: true));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "SMS suppressed (NullSmsProvider)")]
    private static partial void LogSmsSuppressed(ILogger logger);
}
