using Microsoft.EntityFrameworkCore;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Services;

public sealed class ProductAdministration(IDbContextFactory<IdentityDbContext> factory) : IProductAdministration
{
    public async Task<bool> CanManageAsync(Guid tenantId, Guid? productId, Guid actorId, CancellationToken ct)
    {
        await using IdentityDbContext db = await factory.CreateDbContextAsync(ct);
        TenantId tenant = TenantId.Create(tenantId);
        return productId is Guid product
            ? await DirectoryAccess.ManagedProducts(db, actorId).AnyAsync(p => p.TenantId == tenant && p.Id == ProductId.Create(product), ct)
            : await DirectoryAccess.ManagedTenants(db, actorId).AnyAsync(t => t.Id == tenant, ct);
    }

    public async Task<Guid?> FindApplicationAsync(Guid tenantId, Guid productId, string clientId, Guid actorId, CancellationToken ct)
    {
        await using IdentityDbContext db = await factory.CreateDbContextAsync(ct);
        TenantId tenant = TenantId.Create(tenantId);
        ProductId product = ProductId.Create(productId);
        IQueryable<Product> managed = DirectoryAccess.ManagedProducts(db, actorId);
        RegisteredClient? application = await DirectoryAccess.ActiveApplications(db, clientId)
            .SingleOrDefaultAsync(c => c.TenantId == tenant && c.ProductId == product
                && managed.Any(p => p.TenantId == c.TenantId && p.Id == c.ProductId), ct);
        return application?.Id.Value;
    }

    public async Task<VerifiedApplication?> ResolveApplicationAsync(string clientId, CancellationToken ct)
    {
        await using IdentityDbContext db = await factory.CreateDbContextAsync(ct);
        RegisteredClient? application = await DirectoryAccess.ActiveApplications(db, clientId).SingleOrDefaultAsync(ct);
        return application is null ? null : new VerifiedApplication(
            application.TenantId.Value, application.ProductId.Value, application.Id.Value, application.ClientId);
    }
}
