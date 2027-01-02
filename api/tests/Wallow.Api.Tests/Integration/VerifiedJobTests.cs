using System.Collections.Concurrent;
using Hangfire;
using Hangfire.States;
using Hangfire.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Channels.Email.ValueObjects;
using Wallow.Notifications.Infrastructure.Jobs;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Notifications.Email;
using Wallow.Shared.Kernel.BackgroundJobs;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Tests.Common.Factories;
using Wallow.Tests.Common.Helpers;

namespace Wallow.Api.Tests.Integration;

// A separate server and schema keep other fixture workers from dequeuing the probe.
public sealed class DeliveryJobFactory : WallowApiFactory
{
    public IEmailService Mail { get; } = Substitute.For<IEmailService>();
    public ConcurrentQueue<Guid> Checkouts { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(Mail);
            services.AddSingleton(Checkouts);
            services.AddScoped<ProbeTenantJob>();
        });
    }
}

public sealed class ProbeTenantJob : ITenantJob
{
    private readonly bool _interrupt;

    public ProbeTenantJob(NotificationsDbContext db, ConcurrentQueue<Guid> checkouts)
    {
        _interrupt = checkouts.IsEmpty;
        checkouts.Enqueue(db.CurrentTenantId.Value);
    }

    public Task ExecuteAsync(CancellationToken cancellationToken) =>
        _interrupt ? Task.FromException(new IOException("Interrupt the first attempt")) : Task.CompletedTask;
}

[Trait("Category", "Integration")]
public sealed class VerifiedJobTests(DeliveryJobFactory factory) : IClassFixture<DeliveryJobFactory>
{
    [Fact]
    public async Task ServerRechecksEachRetryAndOldEmailJobsOnlySendForActiveOwners()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        Guid first = TestConstants.TestTenantId;
        Guid second = await CreateTenantAsync(ct);
        Guid archived = await CreateTenantAsync(ct);
        await SeedFailureAsync(first, "north@example.com", ct);
        await SeedFailureAsync(second, "south@example.com", ct);
        await SeedFailureAsync(archived, "inactive@example.com", ct);

        await using (AsyncServiceScope setup = factory.Services.CreateAsyncScope())
        {
            IdentityDbContext db = setup.ServiceProvider.GetRequiredService<IdentityDbContext>();
            Tenant tenant = await db.Tenants.AsTracking().SingleAsync(row => row.Id == TenantId.Create(archived), ct);
            tenant.Archive(TestConstants.AdminUserId, TimeProvider.System);
            await db.SaveChangesAsync(ct);
        }

        IBackgroundJobClient jobs = factory.Services.GetRequiredService<IBackgroundJobClient>();
        string mailJob = jobs.Enqueue<RetryFailedEmailsJob>(job => job.ExecuteAsync(CancellationToken.None));
        await WaitForSuccessAsync(mailJob, jobs, ct);
        await factory.Mail.Received(1).SendAsync("north@example.com", null, "Retry", "Body", Arg.Any<CancellationToken>());
        await factory.Mail.Received(1).SendAsync("south@example.com", null, "Retry", "Body", Arg.Any<CancellationToken>());
        await factory.Mail.DidNotReceive().SendAsync("inactive@example.com", null, "Retry", "Body", Arg.Any<CancellationToken>());

        foreach (Guid id in new[] { first, second, first })
        {
            await using AsyncServiceScope producer = factory.Services.CreateAsyncScope();
            IServiceProvider services = producer.ServiceProvider;
            using IDisposable owner = (await services.GetRequiredService<IWorkerTenantScope>().BindAsync(id, null, ct))();
            string jobId = services.GetRequiredService<IJobScheduler>().Enqueue<ProbeTenantJob>();
            await WaitForSuccessAsync(jobId, jobs, ct);
            services.GetRequiredService<ITenantContext>().TenantId.Value.Should().Be(id);
        }

        factory.Checkouts.Should().Equal(first, first, second, first);
        await using AsyncServiceScope read = factory.Services.CreateAsyncScope();
        using IDisposable management = read.ServiceProvider.GetRequiredService<IWorkerTenantScope>().BeginManagement("Verify receipts");
        NotificationsDbContext receipts = read.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        (await receipts.EmailMessages.IgnoreQueryFilters().SingleAsync(row => row.TenantId == TenantId.Create(archived), ct))
            .Status.Should().Be(EmailStatus.Failed);
    }

    private async Task<Guid> CreateTenantAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IdentityDbContext db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        Tenant tenant = Tenant.Create("Delivery", $"job-{Guid.NewGuid():N}", TestConstants.AdminUserId, TimeProvider.System);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync(ct);
        return tenant.Id.Value;
    }

    private async Task SeedFailureAsync(Guid id, string to, CancellationToken ct)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        using IDisposable binding = (await scope.ServiceProvider.GetRequiredService<IWorkerTenantScope>().BindAsync(id, null, ct))();
        NotificationsDbContext db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        EmailMessage message = EmailMessage.Create(TenantId.Create(id), EmailAddress.Create(to), null,
            EmailContent.Create("Retry", "Body"), TimeProvider.System);
        message.MarkAsFailed("Initial failure", TimeProvider.System);
        db.EmailMessages.Add(message);
        await db.SaveChangesAsync(ct);
    }

    private async Task WaitForSuccessAsync(string jobId, IBackgroundJobClient jobs, CancellationToken ct)
    {
        JobStorage storage = factory.Services.GetRequiredService<JobStorage>();
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        while (true)
        {
            using IStorageConnection connection = storage.GetConnection();
            StateData? state = connection.GetStateData(jobId);
            if (state?.Name == SucceededState.StateName)
            {
                return;
            }

            if (state?.Name == ScheduledState.StateName)
            {
                // Let the real retry filter decide, then advance only its delay.
                jobs.ChangeState(jobId, new EnqueuedState(), ScheduledState.StateName);
            }

            state?.Name.Should().NotBe(FailedState.StateName, state.Reason);
            await Task.Delay(250, deadline.Token);
        }
    }
}
