using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Kernel.BackgroundJobs;

namespace Wallow.Shared.Infrastructure.BackgroundJobs;

public static class BackgroundJobsExtensions
{
    public static IServiceCollection AddWallowBackgroundJobs(this IServiceCollection services)
    {
        services.AddScoped<IJobScheduler, HangfireJobScheduler>();
        services.AddScoped(typeof(TenantJobRunner<>));
        return services;
    }
}
