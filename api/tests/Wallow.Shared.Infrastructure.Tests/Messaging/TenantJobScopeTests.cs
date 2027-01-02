using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Wallow.Shared.Infrastructure.BackgroundJobs;
using Wallow.Shared.Kernel.BackgroundJobs;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Infrastructure.Tests.Messaging;

[Trait("Category", "CrossTenant")]
public sealed class TenantJobScopeTests
{
    [Fact]
    public async Task RetryTakesAFreshScopeAndRechecksTheOwnerBeforeConstructingTheJob()
    {
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        CancellationToken ct = TestContext.Current.CancellationToken;
        Probe probe = new();
        await using ServiceProvider services = Services(probe);
        TenantJobRunner<SampleJob> runner = new(services.GetRequiredService<IServiceScopeFactory>());

        probe.Fail = true;
        Func<Task> initial = () => runner.ExecuteAsync(first, null, null, ct);
        await initial.Should().ThrowAsync<IOException>();
        probe.Exits.Should().Be(1);
        probe.Fail = false;
        await runner.ExecuteAsync(second, null, null, ct);
        probe.Revoked = first;
        await initial.Should().ThrowAsync<UnauthorizedAccessException>();

        probe.Checks.Should().Equal(first, second, first);
        probe.Constructed.Should().Equal(first, second);
        probe.Exits.Should().Be(2);
    }

    [Fact]
    public async Task CancellationAndMixedOwnershipPreventConstruction()
    {
        Guid id = Guid.NewGuid();
        Probe probe = new();
        await using ServiceProvider services = Services(probe);
        TenantJobRunner<SampleJob> runner = new(services.GetRequiredService<IServiceScopeFactory>());
        Func<Task> cancelled = () => runner.ExecuteAsync(id, null, null, new CancellationToken(true));
        await cancelled.Should().ThrowAsync<OperationCanceledException>();

        CancellationToken ct = TestContext.Current.CancellationToken;
        Func<Task> missing = () => runner.ExecuteAsync(Guid.Empty, null, null, ct);
        await missing.Should().ThrowAsync<UnauthorizedAccessException>();
        Func<Task> mixed = () => runner.ExecuteAsync(id, Guid.NewGuid(), null, ct);
        await mixed.Should().ThrowAsync<UnauthorizedAccessException>();

        probe.Checks.Should().Equal(id);
        probe.Constructed.Should().BeEmpty();
        probe.Exits.Should().Be(1);
    }

    private static ServiceProvider Services(Probe probe)
    {
        ServiceCollection services = new();
        services.AddScoped(_ => Substitute.For<ITenantContext>());
        services.AddScoped(scope =>
        {
            ITenantContext tenant = scope.GetRequiredService<ITenantContext>();
            IWorkerTenantScope worker = Substitute.For<IWorkerTenantScope>();
            worker.BindAsync(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                Guid id = call.ArgAt<Guid>(0);
                probe.Checks.Add(id);
                if (probe.Revoked == id)
                {
                    throw new UnauthorizedAccessException("Revoked");
                }

                return ValueTask.FromResult<Func<IDisposable>>(() =>
                {
                    tenant.IsResolved.Returns(true);
                    tenant.TenantId.Returns(TenantId.Create(id));
                    IDisposable lease = Substitute.For<IDisposable>();
                    lease.When(x => x.Dispose()).Do(_ => probe.Exits++);
                    return lease;
                });
            });
            return worker;
        });
        services.AddScoped(scope => new SampleJob(probe, scope.GetRequiredService<ITenantContext>()));
        return services.BuildServiceProvider(validateScopes: true);
    }

    private sealed class Probe
    {
        public Guid? Revoked { get; set; }
        public bool Fail { get; set; }
        public int Exits { get; set; }
        public List<Guid> Checks { get; } = [];
        public List<Guid> Constructed { get; } = [];
    }

    private sealed class SampleJob : ITenantJob
    {
        private readonly Probe _probe;

        public SampleJob(Probe probe, ITenantContext context)
        {
            _probe = probe;
            probe.Constructed.Add(context.TenantId.Value);
        }

        public Task ExecuteAsync(CancellationToken cancellationToken) =>
            _probe.Fail ? Task.FromException(new IOException("Interrupted")) : Task.CompletedTask;
    }
}
