using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Infrastructure.Core.MultiTenancy;

internal sealed class WorkerTenantScope(
    IServiceProvider services,
    AmbientTenantContext<WallowTenantInfo, TenantId> ambient,
    VerifiedTenantContext context) : IWorkerTenantScope
{
    public ValueTask<Func<IDisposable>> BindAsync(Guid tenantId, Guid? productId, CancellationToken cancellationToken = default) =>
        AuthorizeAsync(tenantId, productId, null, cancellationToken);

    public ValueTask<Func<IDisposable>> BindLifecycleAsync(Guid tenantId, TenantLifecycle lifecycle, CancellationToken cancellationToken = default) =>
        AuthorizeAsync(tenantId, null, lifecycle, cancellationToken);

    public ValueTask<Func<IDisposable>> BindRecipientAsync(Guid tenantId, Guid productId, Guid userId, CancellationToken cancellationToken = default) =>
        AuthorizeAsync(tenantId, productId, null, cancellationToken, userId);

    public IDisposable BindInline(ITenantContext caller)
    {
        if (caller is not VerifiedTenantContext { Current: { } owner })
        {
            throw new UnauthorizedAccessException("The caller has no verified request scope.");
        }

        return Enter(owner);
    }

    public IDisposable BeginMaintenance(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return Enter(null, maintenance: true);
    }

    public IDisposable BeginManagement(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return Enter(null, management: true);
    }

    private async ValueTask<Func<IDisposable>> AuthorizeAsync(
        Guid tenantId, Guid? productId, TenantLifecycle? lifecycle, CancellationToken cancellationToken, Guid? userId = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantId == Guid.Empty || productId == Guid.Empty || userId == Guid.Empty)
        {
            throw new UnauthorizedAccessException("Invalid delivery owner.");
        }

        TenantId id = TenantId.Create(tenantId);
        string? name = await services.GetRequiredService<ITenantDirectory>()
            .VerifyWorkerAsync(id, productId, lifecycle, cancellationToken, userId);
        if (name is null)
        {
            throw new UnauthorizedAccessException("The current directory state does not permit this delivery.");
        }

        // Enter in the caller's execution context after the asynchronous authority check.
        return () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return lifecycle is null
                ? Enter(new WallowTenantInfo(id, tenantId.ToString("D"), name, RegionConfiguration.PrimaryRegion, productId, userId,
                    Subject: userId.HasValue ? $"user:{userId.Value:D}" : string.Empty))
                : Enter(null, management: true);
        };
    }

    private IDisposable Enter(WallowTenantInfo? owner, bool management = false, bool maintenance = false)
    {
        ITenantContext<WallowTenantInfo, TenantId>? previous = ambient.TenantContext.Value;
        try
        {
            if (owner is null)
            {
                services.BeginTenantScope();
            }
            else
            {
                services.BeginTenantScope<TenantId>(owner);
            }

            context.Accept(owner, management, maintenance);
            return new Restore(ambient, context, previous);
        }
        catch
        {
            ambient.TenantContext.Value = previous;
            throw;
        }
    }

    private sealed class Restore(
        AmbientTenantContext<WallowTenantInfo, TenantId> state,
        VerifiedTenantContext tenant,
        ITenantContext<WallowTenantInfo, TenantId>? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            tenant.Clear();
            state.TenantContext.Value = previous;
        }
    }
}
