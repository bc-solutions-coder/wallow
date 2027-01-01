using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Wallow.Notifications.Infrastructure.Persistence.Repositories;
using Wallow.Notifications.Infrastructure.Delivery;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Shared.Contracts.Notifications.Email;

namespace Wallow.Notifications.Infrastructure.Jobs;

public sealed partial class RetryFailedEmailsJob(
    IEmailMessageRepository emailMessageRepository,
    [FromKeyedServices("legacy-smtp")] IEmailService emailService,
    TimeProvider timeProvider,
    ILogger<RetryFailedEmailsJob> logger, IDataProtectionProvider protection, IConfiguration? configuration = null)
{

    public async Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        // Hangfire can retain a job enqueued before the deployment was fenced.
        if (configuration is not null && !NotificationDeployment.CanRetryLegacy(configuration))
        {
            return;
        }
        LogRetryJobStarted(logger);
        int retriedCount = 0;

        try
        {
            IReadOnlyList<EmailMessage> failedMessages = await emailMessageRepository
                .GetFailedRetryableAsync(maxRetries: 3, limit: 100, cancellationToken);

            foreach (EmailMessage message in failedMessages)
            {
                if (message.OperationId is not null || message.CreatedAt <= timeProvider.GetUtcNow().AddDays(-1).UtcDateTime)
                {
                    continue;
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    LegacyMail mail = LegacyMail.Read(message, protection);
                    message.ResetForRetry(timeProvider);

                    await emailService.SendAsync(mail.To, mail.From, mail.Subject, mail.Body, cancellationToken);

                    message.MarkAsSent(timeProvider);
                    retriedCount++;
                    LogEmailRetrySucceeded(logger, message.Id.Value);
                }
                catch (Exception)
                {
                    message.MarkAsFailed("SMTP submission failed.", timeProvider);
                    LogEmailRetryFailed(logger, message.Id.Value);
                }
            }

            await emailMessageRepository.SaveChangesAsync(cancellationToken);
            LogRetryJobCompleted(logger, retriedCount, failedMessages.Count);
        }
        catch (Exception)
        {
            LogRetryJobError(logger);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Starting retry failed emails job")]
    private static partial void LogRetryJobStarted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Email {EmailId} retry succeeded")]
    private static partial void LogEmailRetrySucceeded(ILogger logger, Guid emailId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Email {EmailId} retry failed")]
    private static partial void LogEmailRetryFailed(ILogger logger, Guid emailId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retry failed emails job completed. Retried {RetriedCount}/{TotalCount} emails")]
    private static partial void LogRetryJobCompleted(ILogger logger, int retriedCount, int totalCount);

    [LoggerMessage(Level = LogLevel.Error, Message = "Error during retry failed emails job")]
    private static partial void LogRetryJobError(ILogger logger);
}
