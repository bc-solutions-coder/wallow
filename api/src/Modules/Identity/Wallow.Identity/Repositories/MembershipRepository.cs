using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Repositories;

public sealed class MembershipRepository(IdentityDbContext context) : IMembershipRepository
{
    // These reads select their own user/organization scope and work before tenant resolution.
    public Task<Membership?> GetAsync(Guid userId, Guid organizationId, CancellationToken ct = default)
    {
        TenantId typedOrganizationId = TenantId.Create(organizationId);

        return context.Memberships
            .AsTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.UserId == userId && m.TenantId == typedOrganizationId, ct);
    }

    public async Task<IReadOnlyList<Membership>> GetForUserAsync(
        Guid userId,
        CancellationToken ct = default)
    {
        return await context.Memberships
            .IgnoreQueryFilters()
            .Where(m => m.UserId == userId)
            .ToListAsync(ct);
    }

    // Membership has no tenant filter; the organization predicate below supplies the scope.
    public async Task<IReadOnlyList<Membership>> GetForOrganizationAsync(
        Guid organizationId,
        MembershipStatus? status = null,
        CancellationToken ct = default)
    {
        TenantId typedOrganizationId = TenantId.Create(organizationId);

        IQueryable<Membership> query = context.Memberships
            .Where(m => m.TenantId == typedOrganizationId);

        if (status is not null)
        {
            query = query.Where(m => m.Status == status.Value);
        }

        return await query.ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<Guid, int>> CountActiveByOrganizationAsync(
        IReadOnlyCollection<Guid> organizationIds,
        CancellationToken ct = default)
    {
        if (organizationIds.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }

        List<TenantId> typedIds = [.. organizationIds.Select(TenantId.Create)];

        return await context.Memberships
            .IgnoreQueryFilters()
            .Where(m => typedIds.Contains(m.TenantId) && m.Status == MembershipStatus.Active)
            .GroupBy(m => m.TenantId)
            .Select(group => new { OrganizationId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.OrganizationId.Value, row => row.Count, ct);
    }

    public void Add(Membership membership)
    {
        context.Memberships.Add(membership);
    }

    public void Remove(Membership membership)
    {
        context.Memberships.Remove(membership);
    }

    public Task SaveChangesAsync(CancellationToken ct = default)
    {
        return context.SaveChangesAsync(ct);
    }
}
