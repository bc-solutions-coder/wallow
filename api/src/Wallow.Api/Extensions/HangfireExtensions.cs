using Hangfire;
using Hangfire.Common;
using Hangfire.PostgreSql;
using Wallow.Api.Middleware;
using Wallow.Identity.Infrastructure.Jobs;
using Wallow.Notifications.Infrastructure.Jobs;
using Wallow.Storage.Infrastructure.Jobs;

namespace Wallow.Api.Extensions;

internal static class HangfireExtensions
{
    // Keep queued retries readable in both directions during a rolling upgrade.
    private const string RetryJobName =
        "Wallow.Notifications.Infrastructure.Jobs.RetryFailedEmailsJob, Wallow.Notifications.Infrastructure";

    private const string SweepJobName =
        "Wallow.Storage.Infrastructure.Jobs.OrphanedObjectSweepJob, Wallow.Storage.Infrastructure";

    private const string ExpiredInvitationPruningJobName =
        "Wallow.Identity.Infrastructure.Jobs.ExpiredInvitationPruningJob, Wallow.Identity.Infrastructure";

    private const string OpenIddictTokenPruningJobName =
        "Wallow.Identity.Infrastructure.Jobs.OpenIddictTokenPruningJob, Wallow.Identity.Infrastructure";

    private const string SessionPruningJobName =
        "Wallow.Identity.Infrastructure.Jobs.SessionPruningJob, Wallow.Identity.Infrastructure";

    internal static string SerializeJobType(Type type) =>
        type == typeof(RetryFailedEmailsJob) ? RetryJobName :
        type == typeof(OrphanedObjectSweepJob) ? SweepJobName :
        type == typeof(ExpiredInvitationPruningJob) ? ExpiredInvitationPruningJobName :
        type == typeof(OpenIddictTokenPruningJob) ? OpenIddictTokenPruningJobName :
        type == typeof(SessionPruningJob) ? SessionPruningJobName :
        TypeHelper.SimpleAssemblyTypeSerializer(type);

    internal static Type ResolveJobType(string name) =>
        name switch
        {
            RetryJobName => typeof(RetryFailedEmailsJob),
            SweepJobName => typeof(OrphanedObjectSweepJob),
            ExpiredInvitationPruningJobName => typeof(ExpiredInvitationPruningJob),
            OpenIddictTokenPruningJobName => typeof(OpenIddictTokenPruningJob),
            SessionPruningJobName => typeof(SessionPruningJob),
            _ => TypeHelper.DefaultTypeResolver(name)
        };

    public static IServiceCollection AddHangfireServices(
        this IServiceCollection services, IConfiguration configuration)
    {
        string connectionString = configuration.GetConnectionString("DefaultConnection")!;

        services.AddHangfire((provider, config) =>
        {
            config
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseActivator(new VerifiedJobActivator(provider.GetRequiredService<IServiceScopeFactory>()))
                .UseTypeSerializer(SerializeJobType)
                .UseTypeResolver(ResolveJobType)
                .UseRecommendedSerializerSettings()
                .UsePostgreSqlStorage(opts =>
                    opts.UseNpgsqlConnection(connectionString),
                    new PostgreSqlStorageOptions
                    {
                        SchemaName = "hangfire"
                    });
        });

        services.AddHangfireServer(options =>
        {
            options.ShutdownTimeout = TimeSpan.FromSeconds(15);
            options.StopTimeout = TimeSpan.FromSeconds(5);
        });

        return services;
    }

    public static WebApplication UseHangfireDashboard(
        this WebApplication app)
    {
        bool allowAnonymous = app.Configuration.GetValue<bool>(
            HangfireDashboardAuthFilter.AllowAnonymousConfigurationKey);

        app.UseHangfireDashboard("/hangfire", new DashboardOptions
        {
            Authorization = [new HangfireDashboardAuthFilter(allowAnonymous)],
            DashboardTitle = "Wallow Jobs"
        });

        return app;
    }

}
