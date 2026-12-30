using Hangfire.Common;
using Wallow.Api.Extensions;
using Wallow.Identity.Infrastructure.Jobs;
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

    [Theory]
    [InlineData(typeof(ExpiredInvitationPruningJob), typeof(Task), "Wallow.Identity.Infrastructure.Jobs.ExpiredInvitationPruningJob, Wallow.Identity.Infrastructure")]
    [InlineData(typeof(OpenIddictTokenPruningJob), typeof(Task), "Wallow.Identity.Infrastructure.Jobs.OpenIddictTokenPruningJob, Wallow.Identity.Infrastructure")]
    [InlineData(typeof(SessionPruningJob), typeof(Task<int>), "Wallow.Identity.Infrastructure.Jobs.SessionPruningJob, Wallow.Identity.Infrastructure")]
    public void IdentityPruningJobsKeepTheirPreviousWireNames(Type job, Type result, string original)
    {
        HangfireExtensions.ResolveJobType(original).Should().Be(job);
        job.GetMethod("ExecuteAsync", Type.EmptyTypes)!.ReturnType.Should().Be(result);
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
