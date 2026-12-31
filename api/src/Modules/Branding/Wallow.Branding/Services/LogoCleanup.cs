using Microsoft.Extensions.Logging;
using Wallow.Shared.Contracts.Storage;

namespace Wallow.Branding.Application;

/// <summary>
/// Only pass immutable object keys that never committed or have already been displaced.
/// Cleanup is independent of the HTTP request and cannot turn a committed write into a failure.
/// </summary>
internal static partial class LogoCleanup
{
    public static async Task DeleteAsync(IStorageProvider storage, string? key, ILogger logger)
    {
        if (string.IsNullOrEmpty(key))
        {
            return;
        }

        // Both providers implement idempotent deletion, including a lost acknowledgement.
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
                await storage.DeleteAsync(key, timeout.Token);
                return;
            }
            catch (Exception ex)
            {
                LogDeleteFailed(logger, ex, key, attempt);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove unused branding logo {Key} on attempt {Attempt}")]
    private static partial void LogDeleteFailed(ILogger logger, Exception exception, string key, int attempt);
}
