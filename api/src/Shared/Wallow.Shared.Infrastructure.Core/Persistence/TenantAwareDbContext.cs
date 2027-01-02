using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.EntityFrameworkCore;
using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using Microsoft.EntityFrameworkCore;
using Wallow.Shared.Infrastructure.Core.MultiTenancy;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Infrastructure.Core.Persistence;

public abstract class TenantAwareDbContext<TContext>(DbContextOptions<TContext> options)
    : DbContext(options), ITenantAwareContext, IMultiTenantDbContext<TenantId>
    where TContext : DbContext
{
    private ITenantInfo<TenantId>? _owner;

    public TenantId CurrentTenantId => _owner?.Id ?? default;

    public Guid? CurrentProductId => (_owner as WallowTenantInfo)?.ProductId;
    public Guid? CurrentUserId => (_owner as WallowTenantInfo)?.UserId;

    ITenantInfo<TenantId>? IMultiTenantDbContext<TenantId>.TenantInfo
    {
        get => _owner;
        set
        {
            value?.EnsureValid();
            _owner = value;
        }
    }

    TenantMismatchMode IMultiTenantDbContext<TenantId>.TenantMismatchMode => TenantMismatchMode.Throw;
    TenantNotSetMode IMultiTenantDbContext<TenantId>.TenantNotSetMode => TenantNotSetMode.Throw;

    public void SetTenant(TenantId tenantId)
    {
        _owner = tenantId == default
            ? null
            : new WallowTenantInfo(tenantId, tenantId.Value.ToString("D"), string.Empty, string.Empty);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.ValidateMultiTenantIdType<TenantId>();
    }

    protected void ApplyTenantQueryFilters(ModelBuilder modelBuilder) => modelBuilder.ApplyTenantOwnership();
}
