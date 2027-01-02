using System.Linq.Expressions;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.EntityFrameworkCore;
using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Wallow.Shared.Infrastructure.Core.MultiTenancy;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Infrastructure.Core.Persistence;

public abstract class TenantAwareDbContext<TContext> : DbContext, ITenantAwareContext, IMultiTenantDbContext<TenantId>, ITenantCheckout
    where TContext : DbContext
{
    private readonly TenantLease _lease = new();

    protected TenantAwareDbContext(DbContextOptions<TContext> options) : base(options)
    {
        // EF snapshots change-tracker handlers before the first rental. Registering
        // later loses this hook on the second lease of the same pooled context.
        this.EnforceMultiTenantOnTracking<TenantAwareDbContext<TContext>, TenantId>();
    }

    public TenantId CurrentTenantId => _lease.Owner?.Id ?? default;

    public Guid? CurrentProductId => (_lease.Owner as WallowTenantInfo)?.ProductId;
    public Guid? CurrentUserId => (_lease.Owner as WallowTenantInfo)?.UserId;
    public string CurrentSubject => (_lease.Owner as WallowTenantInfo)?.Subject ?? string.Empty;

    ITenantInfo<TenantId>? IMultiTenantDbContext<TenantId>.TenantInfo
    {
        get => _lease.Owner;
        set => _lease.Owner = value;
    }

    void ITenantCheckout.Bind(IServiceProvider provider) => _lease.Bind(provider);

    TenantMismatchMode IMultiTenantDbContext<TenantId>.TenantMismatchMode => TenantMismatchMode.Throw;
    TenantNotSetMode IMultiTenantDbContext<TenantId>.TenantNotSetMode => TenantNotSetMode.Throw;

    public void SetTenant(TenantId tenantId) => _lease.SetDirectoryOwner(tenantId);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override void Dispose()
    {
        _lease.Reset();
        base.Dispose();
    }

    public override ValueTask DisposeAsync()
    {
        _lease.Reset();
        return base.DisposeAsync();
    }

    private void ValidateWrites()
    {
        this.EnforceMultiTenant<TenantAwareDbContext<TContext>, TenantId>();
        TenantWriteGuard.Validate(this, CurrentTenantId);
        foreach (EntityEntry<ITenantScoped> entry in ChangeTracker.Entries<ITenantScoped>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            if (entry.Entity is IProductScoped or ITenantOrProductScoped)
            {
                PropertyEntry product = entry.Property(nameof(IProductScoped.ProductId));
                if ((entry.Entity is IProductScoped && CurrentProductId is null)
                    || CurrentProductId == Guid.Empty || (Guid?)product.CurrentValue != CurrentProductId
                    || (entry.State != EntityState.Added && (Guid?)product.OriginalValue != CurrentProductId))
                {
                    throw new InvalidOperationException("Product ownership cannot change.");
                }

                if (entry.State == EntityState.Modified)
                {
                    product.IsModified = false;
                }
            }
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.ValidateMultiTenantIdType<TenantId>();
    }

    protected void ApplyTenantQueryFilters(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyTenantOwnership();
        foreach (var entity in modelBuilder.Model.GetEntityTypes().ToArray())
        {
            Type type = entity.ClrType;
            bool required = typeof(IProductScoped).IsAssignableFrom(type);
            if (!required && !typeof(ITenantOrProductScoped).IsAssignableFrom(type))
            {
                continue;
            }

            const string property = nameof(IProductScoped.ProductId);
            var builder = modelBuilder.Entity(type);
            builder.Property(property).IsConcurrencyToken();
            ParameterExpression row = Expression.Parameter(type, "row");
            Expression product = Expression.Property(row, property);
            if (required)
            {
                product = Expression.Convert(product, typeof(Guid?));
            }

            // EF parameterizes the context member on every execution, including a reused rental.
            MemberExpression current = Expression.Property(Expression.Constant(this), nameof(CurrentProductId));
            builder.HasQueryFilter("ProductOwner", Expression.Lambda(Expression.Equal(product, current), row));
        }
    }
}
