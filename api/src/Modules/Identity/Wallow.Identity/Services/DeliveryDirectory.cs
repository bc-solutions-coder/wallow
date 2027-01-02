using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Infrastructure.Services;

/// <summary>Never authorize delivery from a queued address or a cached permission.</summary>
public sealed class DeliveryDirectory(IDbContextFactory<IdentityDbContext> factory, ITenantContext scope) : IDeliveryDirectory
{
    public async Task<DeliveryRecipient?> FindAsync(Guid userId, string? applicationClientId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty || (applicationClientId is not null && string.IsNullOrWhiteSpace(applicationClientId)))
        {
            return null;
        }

        await using IdentityDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        return await Eligible(db, "customer", applicationClientId)
            .Where(user => user.Id == userId)
            .Select(user => new DeliveryRecipient(user.Id, user.EmailConfirmed ? user.Email : null))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DeliveryRecipient>> ReviewersAsync(CancellationToken cancellationToken)
    {
        await using IdentityDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        return await Eligible(db, "inquiries_reviewer", null)
            .OrderBy(user => user.Id)
            .Select(user => new DeliveryRecipient(user.Id, user.EmailConfirmed ? user.Email : null))
            .ToListAsync(cancellationToken);
    }

    private IQueryable<WallowUser> Eligible(IdentityDbContext db, string role, string? applicationClientId)
    {
        if (!scope.IsResolved || scope.IsManagement || scope.IsMaintenance || scope.TenantId == default
            || scope.ProductId is not { } id || id == Guid.Empty)
        {
            return db.Users.Where(user => false);
        }

        TenantId tenant = scope.TenantId;
        ProductId product = ProductId.Create(id);
        IQueryable<WallowUser> users = db.Users.AsNoTracking().Where(user =>
            user.IsActive
            && db.Tenants.Any(t => t.Id == tenant && t.IsActive && t.PlatformSuspendedAt == null && t.ArchivedAt == null)
            && db.Products.Any(p => p.TenantId == tenant && p.Id == product && p.IsActive)
            && db.Memberships.Any(m => m.TenantId == tenant && m.UserId == user.Id && m.Status == MembershipStatus.Active)
            && db.ProductAdmissions.Any(a => a.TenantId == tenant && a.ProductId == product
                && a.UserId == user.Id && a.Role == role));
        if (applicationClientId is not null)
        {
            users = users.Where(user => db.RegisteredClients.Any(client =>
                client.TenantId == tenant && client.ProductId == product && client.ClientId == applicationClientId
                && client.Kind == RegisteredClientKind.Application && client.Status == RegisteredClientStatus.Active
                && client.PlatformSuspendedAt == null));
        }

        return users;
    }
}
