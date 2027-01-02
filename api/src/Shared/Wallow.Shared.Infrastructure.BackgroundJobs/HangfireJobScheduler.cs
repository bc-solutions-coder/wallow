using Hangfire;
using Wallow.Shared.Kernel.BackgroundJobs;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Infrastructure.BackgroundJobs;

public sealed class HangfireJobScheduler(IBackgroundJobClient jobs, ITenantContext current) : IJobScheduler
{
    public string Enqueue<T>() where T : class, ITenantJob
    {
        Guid tenantId = current.TenantId.Value;
        Guid? productId = current.ProductId;
        Guid? userId = current.UserId;
        if (!current.IsResolved || current.IsMaintenance || current.IsManagement
            || tenantId == Guid.Empty || productId == Guid.Empty || userId == Guid.Empty
            || (userId.HasValue && !productId.HasValue))
        {
            throw new UnauthorizedAccessException("Only a verified business owner can enqueue a job.");
        }

        return jobs.Enqueue<TenantJobRunner<T>>(job =>
            job.ExecuteAsync(tenantId, productId, userId, CancellationToken.None));
    }
}
