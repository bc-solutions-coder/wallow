using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Infrastructure.Core.MultiTenancy;
using Wallow.Shared.Infrastructure.Core.Persistence;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Shared.Infrastructure.Core.Extensions;

public static class TenantAwareDbContextExtensions
{
    /// <summary>Install the v11 factory once and bind a context on each checkout.</summary>
    public static IServiceCollection AddTenantDatabase<TContext>(
        this IServiceCollection services, Action<DbContextOptionsBuilder> configure)
        where TContext : TenantAwareDbContext<TContext>
    {
        services.AddWallowTenancy();
        return services.AddPooledMultiTenantDbContext<TContext, TenantId>(configure);
    }
}
