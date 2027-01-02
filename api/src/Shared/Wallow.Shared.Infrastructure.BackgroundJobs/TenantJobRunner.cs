using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Kernel.BackgroundJobs;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Infrastructure.BackgroundJobs;

/// <summary>Hangfire persists the owner, never the current permissions or a service instance.</summary>
public sealed class TenantJobRunner<T>(IServiceScopeFactory scopes) where T : class, ITenantJob
{
    public async Task ExecuteAsync(Guid tenantId, Guid? productId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantId == Guid.Empty || productId == Guid.Empty)
        {
            throw new UnauthorizedAccessException("A job owner is missing.");
        }

        await using AsyncServiceScope attempt = scopes.CreateAsyncScope();
        IServiceProvider services = attempt.ServiceProvider;
        IWorkerTenantScope worker = services.GetRequiredService<IWorkerTenantScope>();
        using IDisposable owner = (await worker.BindAsync(tenantId, productId, cancellationToken))();
        cancellationToken.ThrowIfCancellationRequested();

        ITenantContext current = services.GetRequiredService<ITenantContext>();
        if (!current.IsResolved || current.IsManagement || current.IsMaintenance
            || current.TenantId.Value != tenantId || current.ProductId != productId)
        {
            throw new UnauthorizedAccessException("Scheduled job owner was not verified.");
        }

        // Resolve job dependencies only after entering this attempt's verified scope.
        await services.GetRequiredService<T>().ExecuteAsync(cancellationToken);
    }
}
