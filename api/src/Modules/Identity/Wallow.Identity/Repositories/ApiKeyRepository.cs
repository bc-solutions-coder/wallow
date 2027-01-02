using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Identity;
using Wallow.Identity.Domain.Policies.CreateApiKey;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Infrastructure.Repositories;

public sealed class ApiKeyRepository : IApiKeyRepository
{
    private readonly IdentityDbContext _context;
    private readonly TimeProvider _timeProvider;
    private readonly int _limit;

    public ApiKeyRepository(IdentityDbContext context, TimeProvider timeProvider, ITenantContext tenant, IConfiguration configuration)
    {
        _context = context;
        _timeProvider = timeProvider;
        _limit = configuration.GetValue("ApiKeys:MaxPerUser", 10);

        // Bearer validation may have opened this scoped context before tenant resolution.
        if (tenant.IsResolved)
        {
            _context.SetTenant(tenant.TenantId);
        }
    }

    public async Task<ApiKeyQuotaDecision> TryAddAsync(ApiKey key, CancellationToken ct)
    {
        if (key.TenantId != _context.CurrentTenantId)
        {
            throw new InvalidOperationException("API key issuance requires the selected tenant.");
        }

        // The key and its hash are stable across retries. A commit timeout can mean success.
        try
        {
            ApiKeyQuotaDecision decision = await _context.Database.CreateExecutionStrategy()
                .ExecuteInTransactionAsync(IssueAsync, VerifyAsync, ct);
            if (decision.Allowed)
            {
                _context.ChangeTracker.AcceptAllChanges();
            }

            return decision;
        }
        finally
        {
            // Never let a later SaveChanges flush an insert from an aborted issuance.
            _context.Entry(key).State = EntityState.Detached;
        }

        async Task<ApiKeyQuotaDecision> IssueAsync(CancellationToken token)
        {
            // An owner need not have a local user row. Hold a transaction lock across tenants
            // and take a fresh READ COMMITTED snapshot for the count after any wait.
            string owner = $"identity.api_keys:{key.OwnerId:N}";
            await _context.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({owner}, 0))", token);
            int active = await CountActiveByOwnerAsync(key.OwnerId, token);
            ApiKeyQuotaDecision decision = ApiKeyCreationPolicy.CheckQuota(active, _limit);
            if (decision.Allowed)
            {
                _context.ApiKeys.Add(key);
                await _context.SaveChangesAsync(acceptAllChangesOnSuccess: false, token);
            }

            return decision;
        }

        Task<bool> VerifyAsync(CancellationToken token) =>
            _context.ApiKeys.AnyAsync(candidate => candidate.Id == key.Id &&
                candidate.OwnerId == key.OwnerId && candidate.HashedKey == key.HashedKey, token);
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
            .Where(key => _context.Tenants.Any(t => t.Id == key.TenantId && t.IsActive && t.ArchivedAt == null && t.PlatformSuspendedAt == null)
                && _context.Users.Any(u => u.Id == key.OwnerId && u.IsActive && (u.LockoutEnd == null || u.LockoutEnd <= now))
                && _context.Memberships.Any(m => m.TenantId == key.TenantId && m.UserId == key.OwnerId
                    && m.Status == Wallow.Identity.Domain.Enums.MembershipStatus.Active))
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
