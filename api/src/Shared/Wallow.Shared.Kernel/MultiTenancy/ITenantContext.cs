using Wallow.Shared.Kernel.Identity;

namespace Wallow.Shared.Kernel.MultiTenancy;

public interface ITenantContext
{
    TenantId TenantId { get; }
    string TenantName { get; }
    string Region { get; }
    bool IsResolved { get; }
    Guid? ProductId => null;
    Guid? UserId => null;
    string Subject => UserId is { } userId ? $"user:{userId:D}" : string.Empty;
    bool IsMaintenance => false;
    bool IsManagement => false;
}
