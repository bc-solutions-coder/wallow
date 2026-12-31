using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Wallow.Branding.Application;
using Wallow.Branding.Application.Interfaces;
using Wallow.Branding.Infrastructure.Modules;
using Wallow.Branding.Infrastructure.Persistence;
using Wallow.Branding.Infrastructure.Repositories;
using Wallow.Branding.Infrastructure.Services;
using Wallow.Shared.Contracts.Branding;
using Wallow.Shared.Infrastructure.Core.Extensions;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Branding.Infrastructure.Extensions;

[ExcludeFromCodeCoverage]
public static class BrandingInfrastructureExtensions
{
    public static IServiceCollection AddBrandingInfrastructure(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.AddBrandingPersistence(configuration);
        services.AddReadDbContext<BrandingDbContext>(configuration);
        return services;
    }

    private static void AddBrandingPersistence(
        this IServiceCollection services, IConfiguration configuration)
    {
        int maxPoolSize = configuration.GetValue("Database:MaxPoolSize", 200);
        int minPoolSize = configuration.GetValue("Database:MinPoolSize", 10);

        string defaultConnectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

        services.AddPooledDbContextFactory<BrandingDbContext>((sp, options) =>
        {
            NpgsqlConnectionStringBuilder builder = new(defaultConnectionString)
            {
                MaxPoolSize = maxPoolSize,
                MinPoolSize = minPoolSize
            };
            options.UseNpgsql(builder.ConnectionString, npgsql =>
            {
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BrandingModule.Schema);
                npgsql.EnableRetryOnFailure(
                    maxRetryCount: 5,
                    maxRetryDelay: TimeSpan.FromSeconds(30),
                    errorCodesToAdd: null);
                npgsql.CommandTimeout(30);
            });
            options.AddInterceptors(sp.GetRequiredService<TenantSaveChangesInterceptor>());
        });

        services.AddTenantAwareScopedContext<BrandingDbContext>();

        // Keep the bounded cache separate: other users of the global cache may omit entry sizes.
        services.AddKeyedSingleton<IMemoryCache>("BrandingCache",
            (_, _) => new MemoryCache(new MemoryCacheOptions { SizeLimit = 1000 }));

        services.AddScoped<IClientBrandingRepository, ClientBrandingRepository>();

        services.AddScoped<ClientLogoStorage>();
        services.AddScoped<BrandingWrite>();
        services.AddScoped<UpsertBrandingWorkflow>();
        services.AddScoped<DeleteLogoWorkflow>();
        services.AddScoped<IClientBrandingService, ClientBrandingService>();
        services.TryAddScoped<IClientBrandingProvider, ClientBrandingProvider>();
    }
}
