using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Shared.Kernel.MultiTenancy;

public static class TenantWriteGuard
{
    public static void Validate(DbContext db, TenantId tenantId)
    {
        foreach (EntityEntry<ITenantScoped> entry in db.ChangeTracker.Entries<ITenantScoped>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            if (tenantId == default)
            {
                throw new InvalidOperationException("A tenant-owned write requires a verified owner.");
            }

            PropertyEntry<ITenantScoped, TenantId> owner = entry.Property(row => row.TenantId);
            if (entry.State == EntityState.Added && owner.CurrentValue == default)
            {
                owner.CurrentValue = tenantId;
            }

            if (owner.CurrentValue != tenantId || (entry.State != EntityState.Added && owner.OriginalValue != tenantId))
            {
                throw new InvalidOperationException("A write cannot change tenant ownership.");
            }

            if (entry.State == EntityState.Modified)
            {
                owner.IsModified = false;
            }
        }
    }
}
