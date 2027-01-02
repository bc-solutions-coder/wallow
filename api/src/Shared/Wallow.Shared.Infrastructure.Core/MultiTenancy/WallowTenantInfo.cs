using Finbuckle.MultiTenant.Abstractions;

using Wallow.Shared.Kernel.Identity;

namespace Wallow.Shared.Infrastructure.Core.MultiTenancy;

public sealed record WallowTenantInfo(
    TenantId Id,
    string Identifier,
    string Name,
    string Region,
    Guid? ProductId = null,
    Guid? UserId = null,
    bool IsManagement = false,
    string Subject = "") : ITenantInfo<TenantId>;
