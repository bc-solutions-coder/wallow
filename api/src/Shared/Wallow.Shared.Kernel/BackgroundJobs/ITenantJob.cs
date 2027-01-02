namespace Wallow.Shared.Kernel.BackgroundJobs;

/// <summary>Register each scheduled business job as a scoped service under its concrete type.</summary>
public interface ITenantJob
{
    Task ExecuteAsync(CancellationToken cancellationToken);
}
