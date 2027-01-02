using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wallow.Shared.Kernel.Configuration;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Kernel.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddSharedKernel(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);

        services.AddSingleton(new TenantSaveChangesInterceptor());
        services.TryAddScoped<ITenantConnectionResolver, DefaultTenantConnectionResolver>();

        services.AddOptions<ServiceUrlsOptions>()
            .BindConfiguration(ServiceUrlsOptions.SectionName);

        services.AddOptions<ForkBrandingOptions>()
            .BindConfiguration(ForkBrandingOptions.SectionName);

        return services;
    }
}
