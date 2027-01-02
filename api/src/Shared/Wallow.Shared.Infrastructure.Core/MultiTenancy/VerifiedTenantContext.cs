using Finbuckle.MultiTenant.Abstractions;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Infrastructure.Core.MultiTenancy;

/// <summary>Read the v11 context only in the DI scope that verified this exact binding.</summary>
internal sealed class VerifiedTenantContext(AmbientTenantContext<WallowTenantInfo, TenantId> ambient)
    : ITenantContext
{
    private WallowTenantInfo? _verified;
    private bool _entered;
    private bool _management;
    private bool _maintenance;

    internal WallowTenantInfo? Current =>
        ambient.HasScope && ReferenceEquals(ambient.TenantInfo, _verified) ? _verified : null;

    public TenantId TenantId => Current?.Id ?? default;
    public string TenantName => Current?.Name ?? string.Empty;
    public string Region => Current?.Region ?? RegionConfiguration.PrimaryRegion;
    public Guid? ProductId => Current?.ProductId;
    public Guid? UserId => Current?.UserId;
    public string Subject => Current?.Subject ?? string.Empty;
    public bool IsResolved => Current is not null;
    public bool IsManagement => _management && ambient.HasScope && ambient.TenantInfo is null;
    public bool IsMaintenance => _maintenance && ambient.HasScope && ambient.TenantInfo is null;

    internal void Accept(WallowTenantInfo? info, bool management = false, bool maintenance = false)
    {
        if (_entered || !ambient.HasScope || !ReferenceEquals(ambient.TenantInfo, info)
            || (info is not null && (management || maintenance || info.Id == default || info.ProductId == Guid.Empty)))
        {
            throw new InvalidOperationException("A tenant scope can only accept its verified binding once.");
        }

        _entered = true;
        _verified = info;
        _management = management;
        _maintenance = maintenance;
    }

    internal void Clear()
    {
        _verified = null;
        _management = false;
        _maintenance = false;
    }
}
