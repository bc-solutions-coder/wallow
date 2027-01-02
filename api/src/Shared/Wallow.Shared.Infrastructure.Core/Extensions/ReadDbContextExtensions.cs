using Finbuckle.MultiTenant.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Infrastructure.Core.MultiTenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Infrastructure.Core.Persistence;
using Wallow.Shared.Kernel.Persistence;

namespace Wallow.Shared.Infrastructure.Core.Extensions;

public static class ReadDbContextExtensions
{
    public static IServiceCollection AddReadDbContext<TContext>(
        this IServiceCollection services, IConfiguration configuration)
        where TContext : DbContext
    {
        string? replicaConnection = configuration.GetConnectionString("ReadReplicaConnection");

        string connectionString = string.IsNullOrEmpty(replicaConnection)
            ? configuration.GetConnectionString("DefaultConnection")
              ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.")
            : replicaConnection;

        ReadDbContextFactory<TContext> factory = new(connectionString);
        services.AddSingleton(factory);

        services.AddScoped<IReadDbContext<TContext>>(sp =>
        {
            ReadDbContextFactory<TContext> f = sp.GetRequiredService<ReadDbContextFactory<TContext>>();
            ReadDbContext<TContext> read = f.CreateReadDbContext();
            if (read.Context is IMultiTenantDbContext<TenantId> owned)
            {
                owned.TenantInfo = sp.GetRequiredService<VerifiedTenantContext>().Current;
            }

            return read;
        });

        return services;
    }
}
