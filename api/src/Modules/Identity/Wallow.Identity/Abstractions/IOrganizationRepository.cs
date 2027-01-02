using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Application.Interfaces;

public interface IOrganizationRepository
{
    Task<Tenant?> GetByIdAsync(TenantId id, CancellationToken ct = default);
    Task<List<Tenant>> GetAllAsync(string? search = null, int skip = 0, int take = 20, CancellationToken ct = default);
    Task<List<Tenant>> GetByUserIdAsync(Guid userId, CancellationToken ct = default);
    void Add(Tenant organization);
    Task SaveChangesAsync(CancellationToken ct = default);
}
