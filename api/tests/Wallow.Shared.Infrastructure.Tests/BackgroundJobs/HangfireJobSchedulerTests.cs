using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using NSubstitute;
using Wallow.Shared.Infrastructure.BackgroundJobs;
using Wallow.Shared.Kernel.BackgroundJobs;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Infrastructure.Tests.BackgroundJobs;

public class HangfireJobSchedulerTests
{
    [Fact]
    public void EnqueueSerializesOnlyTheVerifiedOwnerAndTheRegisteredJob()
    {
        IBackgroundJobClient jobs = Substitute.For<IBackgroundJobClient>();
        jobs.Create(Arg.Any<Job>(), Arg.Any<IState>()).Returns("scheduled");
        ITenantContext current = Substitute.For<ITenantContext>();
        Guid tenant = Guid.NewGuid();
        Guid product = Guid.NewGuid();
        Guid recipient = Guid.NewGuid();
        current.TenantId.Returns(TenantId.Create(tenant));
        current.ProductId.Returns(product);
        current.UserId.Returns(recipient);
        current.IsResolved.Returns(true);

        HangfireJobScheduler scheduler = new(jobs, current);
        scheduler.Enqueue<SampleJob>().Should().Be("scheduled");

        Job job = (Job)jobs.ReceivedCalls().Single().GetArguments()[0]!;
        job.Type.Should().Be<TenantJobRunner<SampleJob>>();
        job.Args.Should().Equal(tenant, product, recipient, CancellationToken.None);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void MissingAndPrivilegedScopesCannotEnqueue(bool resolved, bool management, bool maintenance)
    {
        IBackgroundJobClient jobs = Substitute.For<IBackgroundJobClient>();
        ITenantContext current = Substitute.For<ITenantContext>();
        current.IsResolved.Returns(resolved);
        current.IsManagement.Returns(management);
        current.IsMaintenance.Returns(maintenance);
        current.TenantId.Returns(TenantId.New());
        HangfireJobScheduler scheduler = new(jobs, current);

        Action enqueue = () => scheduler.Enqueue<SampleJob>();
        enqueue.Should().Throw<UnauthorizedAccessException>();
        jobs.DidNotReceive().Create(Arg.Any<Job>(), Arg.Any<IState>());
    }

    public sealed class SampleJob : ITenantJob
    {
        public Task ExecuteAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
