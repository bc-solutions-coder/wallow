using Wallow.Shared.Kernel.Identity;

namespace Wallow.Shared.Kernel.MultiTenancy;

public sealed record TenantAuthority(TenantId TenantId, string Name, Guid? ProductId, Guid? UserId, string Subject = "");
