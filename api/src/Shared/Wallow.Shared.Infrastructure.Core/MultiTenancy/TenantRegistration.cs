using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.AspNetCore.Extensions;
using Finbuckle.MultiTenant.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Infrastructure.Core.MultiTenancy;

public static class TenantRegistration
{
    public static IServiceCollection AddWallowTenancy(this IServiceCollection services)
    {
        if (services.Any(s => s.ServiceType == typeof(VerifiedTenantContext)))
        {
            return services;
        }

        services.AddScoped<RequestTenantStore>();
        services.AddMultiTenant<WallowTenantInfo, TenantId>()
            .WithStrategy<RequestTenantStore>(ServiceLifetime.Scoped, sp => sp.GetRequiredService<RequestTenantStore>())
            .WithStore<RequestTenantStore>(ServiceLifetime.Scoped, sp => sp.GetRequiredService<RequestTenantStore>())
            .AddHttpAmbientTenantScope();
        services.AddScoped<VerifiedTenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<VerifiedTenantContext>());
        services.AddScoped<IWorkerTenantScope, WorkerTenantScope>();
        return services;
    }

    public static IApplicationBuilder UseWallowTenancy(this IApplicationBuilder app)
    {
        app.Use(async (http, next) =>
        {
            var ambient = http.RequestServices.GetRequiredService<AmbientTenantContext<WallowTenantInfo, TenantId>>();
            if (!ambient.HasScope || ambient.TenantInfo is not null)
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next(http);
        });
        app.UseMultiTenant<TenantId>();
        return app.Use(async (http, next) =>
        {
            var ambient = http.RequestServices.GetRequiredService<AmbientTenantContext<WallowTenantInfo, TenantId>>();
            var store = http.RequestServices.GetRequiredService<RequestTenantStore>();
            if (!ReferenceEquals(ambient.TenantInfo, store.Verified)
                || (http.User.Identity?.IsAuthenticated == true && http.User.GetTenantId() is not null && store.Verified is null))
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            var scope = http.RequestServices.GetRequiredService<VerifiedTenantContext>();
            scope.Accept(store.Verified);
            try
            {
                await next(http);
            }
            finally
            {
                scope.Clear();
            }
        });
    }
}
