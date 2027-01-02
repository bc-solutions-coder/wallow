using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Shared.Kernel.MultiTenancy;

/// <summary>
/// Applies the resolved tenant to new rows and prevents tenant ID changes on tracked updates.
/// An explicit tenant on the context takes precedence over the injected tenant.
/// </summary>
public class TenantSaveChangesInterceptor(ITenantContext? tenantContext = null) : SaveChangesInterceptor
{
    /// <summary>Applies tenant rules before a synchronous save.</summary>
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData, InterceptionResult<int> result)
    {
        SetTenantId(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    /// <summary>Applies tenant rules before an asynchronous save.</summary>
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        SetTenantId(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void SetTenantId(DbContext? context)
    {
        if (context == null)
        {
            return;
        }

        TenantId owner = context is ITenantAwareContext rental
            ? rental.CurrentTenantId
            : tenantContext is { IsResolved: true } ? tenantContext.TenantId : default;
        TenantWriteGuard.Validate(context, owner);
    }
}
