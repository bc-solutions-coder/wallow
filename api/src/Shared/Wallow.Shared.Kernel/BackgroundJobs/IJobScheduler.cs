namespace Wallow.Shared.Kernel.BackgroundJobs;

/// <summary>Schedule a registered job under the current verified business owner.</summary>
public interface IJobScheduler
{
    string Enqueue<T>() where T : class, ITenantJob;
}
