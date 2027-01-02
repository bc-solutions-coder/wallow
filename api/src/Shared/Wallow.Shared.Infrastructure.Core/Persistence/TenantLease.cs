using Finbuckle.MultiTenant.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Infrastructure.Core.MultiTenancy;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Shared.Infrastructure.Core.Persistence;

/// <summary>Holds the owner of one database rental, including a rental opened by authentication.</summary>
public sealed class TenantLease
{
    private VerifiedTenantContext? _pending;
    private ITenantInfo<TenantId>? _owner;

    public ITenantInfo<TenantId>? Owner
    {
        get
        {
            if (_pending is null)
            {
                return _owner;
            }

            WallowTenantInfo? current = _pending.Current;
            if (_owner is not null && !ReferenceEquals(current, _owner))
            {
                throw new InvalidOperationException("The database lease outlived its verified scope.");
            }

            return _owner ??= current;
        }
        set
        {
            value?.EnsureValid();
            if ((_pending is not null && !ReferenceEquals(_pending.Current, value))
                || (_owner is not null && !ReferenceEquals(_owner, value)))
            {
                throw new InvalidOperationException("A database lease cannot change ownership.");
            }

            _owner = value;
        }
    }

    public void Bind(IServiceProvider provider)
    {
        if (_pending is not null)
        {
            throw new InvalidOperationException("This context was already rented.");
        }

        _pending = provider.GetRequiredService<VerifiedTenantContext>();
        _ = Owner;
    }

    public void SetDirectoryOwner(TenantId tenantId)
    {
        if (Owner?.Id == tenantId)
        {
            return;
        }

        Owner = tenantId == default
            ? null
            : new WallowTenantInfo(tenantId, tenantId.Value.ToString("D"), string.Empty, string.Empty);
    }

    public void Reset()
    {
        _owner = null;
        _pending = null;
    }
}

public interface ITenantCheckout
{
    void Bind(IServiceProvider provider);
}
