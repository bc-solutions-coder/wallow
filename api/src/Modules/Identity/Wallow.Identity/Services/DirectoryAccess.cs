using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Services;

/// <summary>Live management assignments. Platform, tenant, and product authority are independent.</summary>
internal static class DirectoryAccess
{
    internal static Task<bool> IsOperatorAsync(IdentityDbContext db, Guid actor, CancellationToken ct) =>
        db.PlatformOperators.AnyAsync(o => o.UserId == actor && db.Users.Any(u => u.Id == actor && u.IsActive), ct);

    internal static IQueryable<Tenant> ManagedTenants(IdentityDbContext db, Guid actor)
    {
        return db.Tenants.Where(t => t.IsActive && t.PlatformSuspendedAt == null
            && db.Users.Any(u => u.Id == actor && u.IsActive)
            && db.Memberships.Any(m => m.UserId == actor && m.TenantId == t.Id && m.Status == MembershipStatus.Active
                && m.Roles.Any(assignment => db.Roles.Any(r => r.Id == assignment.RoleId
                    && r.TenantId == Guid.Empty && r.NormalizedName == "ADMIN"))));
    }

    internal static IQueryable<Product> ManagedProducts(IdentityDbContext db, Guid actor)
    {
        IQueryable<Tenant> tenants = ManagedTenants(db, actor);
        return db.Products.Where(p => p.IsActive && (tenants.Any(t => t.Id == p.TenantId)
            || (db.Users.Any(u => u.Id == actor && u.IsActive)
                && db.Tenants.Any(t => t.Id == p.TenantId && t.IsActive && t.PlatformSuspendedAt == null)
                && db.Memberships.Any(m => m.TenantId == p.TenantId && m.UserId == actor && m.Status == MembershipStatus.Active)
                && db.ProductAdmissions.Any(a => a.TenantId == p.TenantId && a.ProductId == p.Id
                    && a.UserId == actor && a.Role == "product_admin"))));
    }

    internal static IQueryable<RegisteredClient> ActiveApplications(IdentityDbContext db, string clientId) =>
        db.RegisteredClients.Where(c => c.ClientId == clientId
            && c.Kind == RegisteredClientKind.Application && c.Status == RegisteredClientStatus.Active
            && c.PlatformSuspendedAt == null
            && db.Tenants.Any(t => t.Id == c.TenantId && t.IsActive && t.PlatformSuspendedAt == null)
            && db.Products.Any(p => p.TenantId == c.TenantId && p.Id == c.ProductId && p.IsActive));
}
