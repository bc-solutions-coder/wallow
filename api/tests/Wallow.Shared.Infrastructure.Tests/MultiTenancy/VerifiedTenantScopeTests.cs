using System.Security.Claims;
using AwesomeAssertions;
using Finbuckle.MultiTenant.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Infrastructure.Core.MultiTenancy;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Shared.Infrastructure.Tests.MultiTenancy;

public sealed class VerifiedTenantScopeTests
{
    [Theory]
    [InlineData("valid", 200, 1)]
    [InlineData("missing", 403, 1)]
    [InlineData("conflicting", 403, 1)]
    [InlineData("early", 403, 0)]
    [InlineData("malformed", 403, 0)]
    public async Task HttpResolutionRequiresOneMatchingLiveOwner(string scenario, int status, int lookups)
    {
        TenantId owner = TenantId.New();
        Guid product = Guid.NewGuid();
        DirectoryStub directory = new(scenario == "conflicting" ? TenantId.New() : owner, product)
        {
            Active = scenario != "missing"
        };
        await using ServiceProvider services = Build(directory);
        await using AsyncServiceScope request = services.CreateAsyncScope();
        var app = new ApplicationBuilder(services);
        ITenantContext tenant = request.ServiceProvider.GetRequiredService<ITenantContext>();
        bool called = false;
        services.GetRequiredService<IStartupFilter>().Configure(pipeline =>
        {
            pipeline.Use(async (http, next) =>
            {
                tenant.IsResolved.Should().BeFalse();
                if (scenario == "early")
                {
                    http.RequestServices.BeginTenantScope<TenantId>(new WallowTenantInfo(owner, "early", "early", "other"));
                }

                await next(http);
            });
            pipeline.UseWallowTenancy();
            pipeline.Run(_ =>
            {
                called = true;
                tenant.TenantId.Should().Be(owner);
                tenant.ProductId.Should().Be(product);
                tenant.Region.Should().Be(RegionConfiguration.PrimaryRegion);
                return Task.CompletedTask;
            });
        })(app);

        DefaultHttpContext http = new()
        {
            RequestServices = request.ServiceProvider,
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("org_id", scenario == "malformed" ? "invalid" : owner.Value.ToString())], "unit"))
        };
        http.Request.Headers["X-Tenant-Region"] = "untrusted";
        await app.Build()(http);

        called.Should().Be(status == StatusCodes.Status200OK);
        http.Response.StatusCode.Should().Be(status);
        directory.Lookups.Should().Be(lookups);
        tenant.IsResolved.Should().BeFalse();
    }

    [Fact]
    public async Task NestedWorkersRestoreTheirParentAfterDisposalAndCancellation()
    {
        TenantId parent = TenantId.New();
        Guid product = Guid.NewGuid();
        await using ServiceProvider provider = Build(new DirectoryStub(parent, product));
        await using AsyncServiceScope outer = provider.CreateAsyncScope();
        ITenantContext tenant = outer.ServiceProvider.GetRequiredService<ITenantContext>();
        IWorkerTenantScope worker = outer.ServiceProvider.GetRequiredService<IWorkerTenantScope>();
        Func<IDisposable> enter = await worker.BindAsync(parent.Value, product, TestContext.Current.CancellationToken);
        using (enter())
        {
            tenant.TenantId.Should().Be(parent);
            Action repeat = () => enter();
            repeat.Should().Throw<InvalidOperationException>();
            await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
            {
                await using AsyncServiceScope inner = provider.CreateAsyncScope();
                var child = inner.ServiceProvider.GetRequiredService<IWorkerTenantScope>();
                var view = inner.ServiceProvider.GetRequiredService<ITenantContext>();
                view.IsResolved.Should().BeFalse();
                using (child.BeginMaintenance("run scheduled work"))
                {
                    await Task.Yield();
                    view.IsMaintenance.Should().BeTrue();
                    view.IsResolved.Should().BeFalse();
                    tenant.IsResolved.Should().BeFalse();
                }

                tenant.TenantId.Should().Be(parent);
                using CancellationTokenSource cancelled = new();
                await cancelled.CancelAsync();
                Func<Task> attempt = async () => await child.BindAsync(parent.Value, product, cancelled.Token);
                await attempt.Should().ThrowAsync<OperationCanceledException>();
                tenant.TenantId.Should().Be(parent);
            }));
            tenant.ProductId.Should().Be(product);
        }

        tenant.IsResolved.Should().BeFalse();
    }

    private static ServiceProvider Build(DirectoryStub directory)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSharedKernel();
        services.AddSingleton<ITenantDirectory>(directory);
        services.AddWallowTenancy().AddWallowTenancy();
        services.Count(s => s.ServiceType == typeof(ITenantContext)).Should().Be(1);
        services.Should().NotContain(s => s.ServiceType == typeof(ITenantContextSetter));
        return services.BuildServiceProvider(validateScopes: true);
    }

    private sealed class DirectoryStub(TenantId owner, Guid product) : ITenantDirectory
    {
        public bool Active { get; init; } = true;
        public int Lookups { get; private set; }

        public Task<TenantAuthority?> VerifyRequestAsync(HttpContext context, CancellationToken cancellationToken)
        {
            Lookups++;
            return Task.FromResult(Active ? new TenantAuthority(owner, "Owner", product, null) : null);
        }

        public async Task<string?> VerifyWorkerAsync(TenantId tenantId, Guid? productId, TenantLifecycle? lifecycle,
            CancellationToken cancellationToken, Guid? recipientId = null)
        {
            await Task.Yield();
            return tenantId == owner && productId == product ? "Owner" : null;
        }
    }
}
