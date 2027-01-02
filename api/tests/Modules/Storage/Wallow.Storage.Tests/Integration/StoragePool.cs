using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Shared.Infrastructure.Core.MultiTenancy;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Storage.Infrastructure.Persistence;

namespace Wallow.Storage.Tests.Integration;

internal sealed class StoragePool : IAsyncDisposable
{
    private readonly ServiceProvider _provider;

    public StoragePool(string connectionString)
    {
        ServiceCollection services = new();
        services.AddScoped<ITenantContext<TenantId>, LeaseOwner>();
        services.AddPooledMultiTenantDbContext<StorageDbContext, TenantId>(
            b => b.UseNpgsql(connectionString), poolSize: 1);
        _provider = services.BuildServiceProvider(validateScopes: true);
    }

    public AsyncServiceScope Rent(TenantId tenantId, Guid? productId, string subject, out StorageDbContext context)
    {
        AsyncServiceScope scope = _provider.CreateAsyncScope();
        try
        {
            scope.ServiceProvider.GetRequiredService<ITenantContext<TenantId>>().TenantInfo =
                new WallowTenantInfo(tenantId, tenantId.Value.ToString("D"), "test", RegionConfiguration.PrimaryRegion,
                    productId, Subject: subject);
            context = scope.ServiceProvider.GetRequiredService<StorageDbContext>();
            return scope;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    public ValueTask DisposeAsync() => _provider.DisposeAsync();

    private sealed class LeaseOwner : ITenantContext<TenantId>
    {
        public ITenantInfo<TenantId>? TenantInfo { get; set; }
    }
}
