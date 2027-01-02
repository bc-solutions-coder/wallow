namespace Wallow.Shared.Kernel.MultiTenancy;

public interface IWorkerTenantScope
{
    ValueTask<Func<IDisposable>> BindAsync(Guid tenantId, Guid? productId, CancellationToken cancellationToken = default);
    ValueTask<Func<IDisposable>> BindLifecycleAsync(Guid tenantId, TenantLifecycle lifecycle, CancellationToken cancellationToken = default);
    ValueTask<Func<IDisposable>> BindRecipientAsync(Guid tenantId, Guid productId, Guid userId, CancellationToken cancellationToken = default);
    IDisposable BindInline(ITenantContext caller);
    IDisposable BeginManagement(string reason);
    IDisposable BeginMaintenance(string reason);
}
