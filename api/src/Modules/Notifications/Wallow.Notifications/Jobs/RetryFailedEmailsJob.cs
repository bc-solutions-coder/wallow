using Microsoft.Extensions.Logging;

namespace Wallow.Notifications.Infrastructure.Jobs;

// Preserve the historical Hangfire type and method for already queued jobs.
// Failed SMTP calls may have reached the relay. Never infer permission to resend.
public sealed partial class RetryFailedEmailsJob(ILogger<RetryFailedEmailsJob> logger)
{
    public Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LogRetiredJob(logger);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Retired email retry job skipped. Reconcile legacy failures before issuing a new request.")]
    private static partial void LogRetiredJob(ILogger logger);
}
