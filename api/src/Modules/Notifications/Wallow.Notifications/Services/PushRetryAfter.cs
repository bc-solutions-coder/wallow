using System.Net.Http.Headers;

namespace Wallow.Notifications.Infrastructure.Services;

internal static class PushRetryAfter
{
    internal static TimeSpan? Read(RetryConditionHeaderValue? hint)
    {
        TimeSpan? delay = hint?.Delta ?? (hint?.Date - DateTimeOffset.UtcNow);
        return delay is TimeSpan value ? TimeSpan.FromSeconds(Math.Clamp(value.TotalSeconds, 1, 86400)) : null;
    }
}
