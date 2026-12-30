using Hangfire.Common;
using Wallow.Api.Extensions;
using Wallow.Notifications.Infrastructure.Jobs;
using Wallow.Storage.Infrastructure.Jobs;

namespace Wallow.Api.Tests.Extensions;

public sealed class HangfireJobCompatibilityTests
{
    [Fact]
    public void QueuedEmailRetriesCanBeReadBeforeAndAfterUpgrade()
    {
        const string original = "Wallow.Notifications.Infrastructure.Jobs.RetryFailedEmailsJob, Wallow.Notifications.Infrastructure";
        Type job = HangfireExtensions.ResolveJobType(original);

        job.Should().Be<RetryFailedEmailsJob>();
        job.GetMethod("ExecuteAsync", [typeof(CancellationToken)])!.ReturnType.Should().Be<Task>();
        HangfireExtensions.SerializeJobType(job).Should().Be(original);
        HangfireExtensions.ResolveJobType(TypeHelper.SimpleAssemblyTypeSerializer(job)).Should().Be(job);
    }

    [Fact]
    public void QueuedStorageSweepsCanBeReadBeforeAndAfterUpgrade()
    {
        const string original = "Wallow.Storage.Infrastructure.Jobs.OrphanedObjectSweepJob, Wallow.Storage.Infrastructure";
        Type job = HangfireExtensions.ResolveJobType(original);

        job.Should().Be<OrphanedObjectSweepJob>();
        job.GetMethod("ExecuteAsync", [typeof(CancellationToken)])!.ReturnType.Should().Be<Task<int>>();
        HangfireExtensions.SerializeJobType(job).Should().Be(original);
        HangfireExtensions.ResolveJobType(TypeHelper.SimpleAssemblyTypeSerializer(job)).Should().Be(job);
    }

    [Fact]
    public void UnrelatedTypesKeepTheExistingHangfireFormat()
    {
        Type type = typeof(CancellationToken);
        string serialized = HangfireExtensions.SerializeJobType(type);

        serialized.Should().Be(TypeHelper.SimpleAssemblyTypeSerializer(type));
        HangfireExtensions.ResolveJobType(serialized).Should().Be(type);
    }
}
