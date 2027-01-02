using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Domain.Errors;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Infrastructure.Core.Messaging;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wolverine.EntityFrameworkCore;

namespace Wallow.Identity.Infrastructure.Services;

/// <summary>Both issuance and redemption use the same live delegation ceiling.</summary>
internal static class AdmissionPolicy
{
    internal static ForbiddenAccessException Denied() => new(IdentityErrors.GrantDenied);

    internal static Task<bool> IsTenantAdminAsync(IdentityDbContext db, Guid actor, TenantId tenant, CancellationToken ct) =>
        DirectoryAccess.ManagedTenants(db, actor).AnyAsync(t => t.Id == tenant, ct);

    internal static Task<bool> IsProductAdminAsync(IdentityDbContext db, Guid actor, TenantId tenant, ProductId product, CancellationToken ct) =>
        DirectoryAccess.ManagedProducts(db, actor).AnyAsync(p => p.TenantId == tenant && p.Id == product, ct);

    internal static async Task<bool> CanDelegateAsync(IdentityDbContext db, Guid actor, TenantId tenant,
        ProductId? product, string role, CancellationToken ct)
    {
        if (product is null)
        {
            return role switch
            {
                "admin" => await DirectoryAccess.IsOperatorAsync(db, actor, ct)
                    && await db.Tenants.AnyAsync(t => t.Id == tenant && t.IsActive && t.PlatformSuspendedAt == null, ct),
                "member" => await IsTenantAdminAsync(db, actor, tenant, ct),
                _ => false
            };
        }

        if (!await IsProductAdminAsync(db, actor, tenant, product.Value, ct))
        {
            return false;
        }

        return role == "customer" || (role is "product_admin" or "inquiries_reviewer" or "metadata_reader" or "insights_viewer"
            && await IsTenantAdminAsync(db, actor, tenant, ct));
    }

    internal static async Task<Membership> ActiveMemberAsync(IdentityDbContext db, TenantId tenant,
        Guid user, bool allowNew, TimeProvider time, CancellationToken ct)
    {
        Membership? member = await db.Memberships.AsTracking()
            .SingleOrDefaultAsync(m => m.TenantId == tenant && m.UserId == user, ct);
        if (member is null && allowNew)
        {
            member = Membership.JoinAsCustomer(user, tenant, time);
            db.Memberships.Add(member);
        }

        return member is { Status: MembershipStatus.Active } ? member : throw Denied();
    }

    internal static async Task AddRoleAsync(IdentityDbContext db, Product product, Membership member,
        string role, Guid actor, TimeProvider time, CancellationToken ct)
    {
        if (!await db.ProductAdmissions.AnyAsync(a => a.TenantId == member.TenantId && a.ProductId == product.Id
            && a.UserId == member.UserId && a.Role == role, ct))
        {
            db.ProductAdmissions.Add(ProductAdmission.Grant(product, member, role, actor, time));
        }
    }

    // Enrollment runs in an account or administration request. The tracked grant
    // supplies the delivery address without conferring product rights on that caller.
    internal static async Task SaveRolesAsync(IdentityDbContext db, IDbContextOutbox outbox, CancellationToken ct)
    {
        ProductAdmission[] added = db.ChangeTracker.Entries<ProductAdmission>()
            .Where(entry => entry.State == EntityState.Added && entry.Entity.Role == "customer")
            .Select(entry => entry.Entity)
            .ToArray();
        if (added.Length == 0)
        {
            await db.SaveChangesAsync(ct);
            return;
        }

        outbox.Enroll(db);
        foreach (ProductAdmission grant in added)
        {
            ProductCustomerEnrolledEvent welcome = new()
            {
                TenantId = grant.TenantId.Value,
                ProductId = grant.ProductId.Value,
                UserId = grant.UserId
            };
            await outbox.PublishAsync(welcome, TenantDelivery.For(welcome.TenantId, welcome.ProductId));
        }

        await outbox.SaveChangesAndFlushMessagesAsync(ct);
    }

    internal static Task<Guid> AdminRoleAsync(IdentityDbContext db, CancellationToken ct) =>
        db.Roles.Where(r => r.TenantId == Guid.Empty && r.NormalizedName == "ADMIN").Select(r => r.Id).SingleAsync(ct);
}
