using Microsoft.Extensions.DependencyInjection.Extensions;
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
        services.AddPooledMultiTenantDbContext<TContext, TenantId>(configure);
        // Retain the v11 checkout and tracking handler. Remove the unbound registration
        // installed by EF so IEnumerable<TContext> cannot return a second rental.
        Func<IServiceProvider, object> rent = services.Last(d => d.ServiceType == typeof(TContext)).ImplementationFactory!;
        services.RemoveAll<TContext>();
        return services.AddScoped(sp =>
        {
            TContext context = (TContext)rent(sp);
            try
            {
                ((ITenantCheckout)context).Bind(sp);
                return context;
            }
            catch
            {
                context.Dispose();
                throw;
            }
        });
    }
}
