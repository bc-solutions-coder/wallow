using Hangfire;
using Hangfire.Common;
using Wallow.Api.Jobs;
using Wallow.Identity.Infrastructure.Jobs;
using Wallow.Notifications.Infrastructure.Jobs;
using Wallow.Shared.Infrastructure.BackgroundJobs;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Storage.Infrastructure.Jobs;

namespace Wallow.Api.Extensions;

internal sealed class VerifiedJobActivator(IServiceScopeFactory scopes) : JobActivator
{
    public override JobActivatorScope BeginScope(JobActivatorContext context)
    {
        Job job = context.BackgroundJob.Job;
        if (job.Method.IsStatic || job.Method.Name != "ExecuteAsync")
        {
            throw new UnauthorizedAccessException("Unknown scheduled operation.");
        }

        return new Attempt(scopes.CreateScope(), job.Type);
    }

    private sealed class Attempt(IServiceScope scope, Type scheduled) : JobActivatorScope
    {
        private IDisposable? _binding;

        public override object Resolve(Type type)
        {
            if (type != scheduled || _binding is not null)
            {
                throw new UnauthorizedAccessException("Scheduled owner cannot be changed.");
            }

            IServiceProvider services = scope.ServiceProvider;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(TenantJobRunner<>))
            {
                // The runner has no business dependencies. It checks the serialized owner
                // asynchronously before constructing the registered job in a new DI scope.
                return services.GetRequiredService(type);
            }

            IWorkerTenantScope worker = services.GetRequiredService<IWorkerTenantScope>();
            if (type == typeof(OrphanedObjectSweepJob))
            {
                _binding = worker.BeginMaintenance(type.Name);
            }
            else if (type == typeof(SystemHeartbeatJob) || type == typeof(RetryFailedEmailsJob)
                || type == typeof(OpenIddictTokenPruningJob) || type == typeof(ExpiredInvitationPruningJob)
                || type == typeof(SessionPruningJob))
            {
                _binding = worker.BeginManagement(type.Name);
            }
            else
            {
                throw new UnauthorizedAccessException("Unclassified Hangfire job.");
            }

            return ActivatorUtilities.GetServiceOrCreateInstance(services, type);
        }

        public override void DisposeScope()
        {
            try
            {
                _binding?.Dispose();
            }
            finally
            {
                scope.Dispose();
            }
        }
    }
}
