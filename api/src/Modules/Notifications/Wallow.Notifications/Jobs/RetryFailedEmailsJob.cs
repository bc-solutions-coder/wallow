using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Jobs;

/// <summary>Keep the persisted Hangfire entry point while dispatching each owner independently.</summary>
public sealed partial class RetryFailedEmailsJob(
    IServiceScopeFactory scopes,
    ITenantContext current,
    IDbContextFactory<NotificationsDbContext> database,
    ILogger<RetryFailedEmailsJob> logger)
{
    public async Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        if (!current.IsManagement || current.IsResolved || current.IsMaintenance)
        {
            throw new UnauthorizedAccessException("Only the retry dispatcher may enumerate owners.");
        }

        // A management query may project distinct keys only. Never materialize mail
        // or use this context to update a delivery or contact a provider.
        await using NotificationsDbContext directory = await database.CreateDbContextAsync(cancellationToken);
        TenantId[] owners = await directory.EmailMessages.IgnoreQueryFilters().AsNoTracking()
            .Where(row => row.Status == EmailStatus.Failed && row.RetryCount < 3)
            .Select(row => row.TenantId)
            .Distinct()
            .ToArrayAsync(cancellationToken);

        foreach (TenantId tenant in owners)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using AsyncServiceScope attempt = scopes.CreateAsyncScope();
            IWorkerTenantScope worker = attempt.ServiceProvider.GetRequiredService<IWorkerTenantScope>();
            Func<IDisposable> enter;
            try
            {
                enter = await worker.BindAsync(tenant.Value, null, cancellationToken);
            }
            catch (UnauthorizedAccessException)
            {
                LogUnavailableOwner(logger, tenant.Value);
                continue;
            }

            using IDisposable binding = enter();
            RetryEmailBatch batch = ActivatorUtilities.CreateInstance<RetryEmailBatch>(attempt.ServiceProvider);
            await batch.ExecuteAsync(cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mail retry skipped for inactive owner {TenantId}")]
    private static partial void LogUnavailableOwner(ILogger logger, Guid tenantId);
}
