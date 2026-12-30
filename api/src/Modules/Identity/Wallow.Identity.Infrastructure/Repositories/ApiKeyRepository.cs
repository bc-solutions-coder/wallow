using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Identity;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Infrastructure.Repositories;

public sealed class ApiKeyRepository : IApiKeyRepository
{
    private readonly IdentityDbContext _context;
    private readonly TimeProvider _timeProvider;

    public ApiKeyRepository(IdentityDbContext context, TimeProvider timeProvider, ITenantContext tenant)
    {
        _context = context;
        _timeProvider = timeProvider;

        // Bearer validation may have opened this scoped context before tenant resolution.
        if (tenant.IsResolved)
        {
            _context.SetTenant(tenant.TenantId);
        }
    }

    public async Task AddAsync(ApiKey key, CancellationToken ct)
    {
        _context.ApiKeys.Add(key);
        await _context.SaveChangesAsync(ct);
    }

    public Task<int> CountActiveByOwnerAsync(Guid ownerId, CancellationToken ct)
    {
        // MaxPerUser spans organizations. Only an aggregate for this owner leaves the database.
        DateTimeOffset now = _timeProvider.GetUtcNow();
        return _context.ApiKeys.IgnoreQueryFilters()
            .CountAsync(key => key.OwnerId == ownerId && !key.IsRevoked &&
                (key.ExpiresAt == null || key.ExpiresAt > now), ct);
    }

    public async Task<bool> TryRecordUsageAsync(ApiKeyId id, CancellationToken ct)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        int affected = await _context.ApiKeys
            .Where(key => key.Id == id && !key.IsRevoked && (key.ExpiresAt == null || key.ExpiresAt > now))
            .ExecuteUpdateAsync(update => update.SetProperty(key => key.LastUsedAt, now), ct);
        return affected == 1;
    }

    public Task<ApiKey?> GetByHashAsync(string hash, Guid tenantId, CancellationToken ct)
    {
        TenantId tid = new(tenantId);
        return _context.ApiKeys
            .AsTracking()
            .FirstOrDefaultAsync(x => x.HashedKey == hash && x.TenantId == tid, ct);
    }

    public Task<ApiKey?> GetByHashAsync(string hash, CancellationToken ct = default)
    {
        // Authentication precedes tenant resolution. The globally unique hash identifies
        // the owner. All management queries below still use the tenant filter.
        return _context.ApiKeys
            .IgnoreQueryFilters()
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.HashedKey == hash, ct);
    }

    public Task<ApiKey?> GetByIdAsync(ApiKeyId id, CancellationToken ct = default)
    {
        return _context.ApiKeys
            .AsTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct);
    }

    public Task<List<ApiKey>> ListByOwnerAsync(Guid ownerId, Guid tenantId, CancellationToken ct)
    {
        TenantId tid = new(tenantId);
        return _context.ApiKeys
            .Where(x => x.OwnerId == ownerId && x.TenantId == tid)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(ct);
    }

    public Task<List<ApiKey>> ListByTenantAsync(Guid tenantId, CancellationToken ct)
    {
        TenantId tid = new(tenantId);
        return _context.ApiKeys
            .Where(x => x.TenantId == tid)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(ct);
    }

    public void UseTenant(Guid tenantId)
    {
        _context.SetTenant(new TenantId(tenantId));
    }

    public async Task RevokeAsync(ApiKeyId id, Guid tenantId, Guid revokedBy, CancellationToken ct)
    {
        TenantId tid = new(tenantId);
        ApiKey? key = await _context.ApiKeys
            .AsTracking()
            .FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tid, ct);

        if (key is null)
        {
            return;
        }

        key.Revoke(revokedBy, _timeProvider);
        await _context.SaveChangesAsync(ct);
    }
}
