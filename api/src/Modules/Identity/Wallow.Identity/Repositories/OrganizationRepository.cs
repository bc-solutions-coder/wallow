using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Enums;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Repositories;

public sealed class OrganizationRepository(IdentityDbContext context) : IOrganizationRepository
{
    // Cross-organization reads bypass tenant filters; callers must authorize the addressed
    // organization, not merely a permission held in their ambient tenant.
    public Task<Tenant?> GetByIdAsync(TenantId id, CancellationToken ct = default)
    {
        return context.Tenants
            .AsTracking()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(o => o.Id == id, ct);
    }

    public Task<List<Tenant>> GetAllAsync(string? search = null, int skip = 0, int take = 20, CancellationToken ct = default)
    {
        IQueryable<Tenant> query = context.Tenants
            .IgnoreQueryFilters();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(o => o.Name.Contains(search));
        }

        return query
            .OrderBy(o => o.Name)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct);
    }

    // Membership status controls inclusion; this query does not filter organization state.
    public Task<List<Tenant>> GetByUserIdAsync(Guid userId, CancellationToken ct = default)
    {
        IQueryable<TenantId> activeOrganizationIds = context.Memberships
            .IgnoreQueryFilters()
            .Where(m => m.UserId == userId && m.Status == MembershipStatus.Active)
            .Select(m => m.TenantId);

        return context.Tenants
            .IgnoreQueryFilters()
            .Where(o => activeOrganizationIds.Contains(o.Id))
            .OrderBy(o => o.Name)
            .ToListAsync(ct);
    }

    public void Add(Tenant organization)
    {
        context.Tenants.Add(organization);
    }

    public Task SaveChangesAsync(CancellationToken ct = default)
    {
        return context.SaveChangesAsync(ct);
    }
}
