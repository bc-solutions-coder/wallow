using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Errors;
using Wallow.Identity.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Services;

/// <summary>Directory operations are limited to live administrative assignments, independently of data roles.</summary>
public sealed class ManagementDirectory(IdentityDbContext db, TimeProvider time) : IManagementDirectory
{
    public async Task<TenantDirectoryView> TenantsAsync(Guid actorId, CancellationToken ct)
    {
        bool isOperator = await DirectoryAccess.IsOperatorAsync(db, actorId, ct);
        IQueryable<Tenant> managed = DirectoryAccess.ManagedTenants(db, actorId);
        IQueryable<Product> delegated = DirectoryAccess.ManagedProducts(db, actorId);
        List<TenantRow> rows = await db.Tenants
            .Where(t => isOperator || managed.Any(m => m.Id == t.Id) || delegated.Any(p => p.TenantId == t.Id))
            .OrderBy(t => t.Name).ThenBy(t => t.Id)
            .Select(t => new TenantRow(t.Id, t.Name, t.Slug, managed.Any(m => m.Id == t.Id)))
            .ToListAsync(ct);
        return new TenantDirectoryView(isOperator, rows
            .Select(r => new ManagedTenant(r.Id.Value, r.Name, r.Slug, isOperator, r.CanManage)).ToList());
    }

    public async Task<ManagedTenant> CreateTenantAsync(Guid actorId, DirectoryEntry entry, CancellationToken ct)
    {
        await RequireOperatorAsync(actorId, ct);
        DirectoryName name = new(entry.Name, entry.Slug);
        Tenant tenant = Tenant.Create(name.Name, name.Slug, actorId, time);
        db.Tenants.Add(tenant);
        db.Products.Add(Product.CreateDefault(tenant.Id));
        await SaveAsync(ct);
        return new ManagedTenant(tenant.Id.Value, tenant.Name, tenant.Slug, true, false);
    }

    public async Task<ManagedTenant> UpdateTenantAsync(Guid actorId, Guid tenantId, DirectoryEntry entry, CancellationToken ct)
    {
        await RequireOperatorAsync(actorId, ct);
        TenantId id = TenantId.Create(tenantId);
        Tenant tenant = await db.Tenants.AsTracking().SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw Hidden(tenantId);
        tenant.Rename(new DirectoryName(entry.Name, entry.Slug), actorId, time);
        await SaveAsync(ct);
        bool delegated = await DirectoryAccess.ManagedTenants(db, actorId).AnyAsync(t => t.Id == id, ct);
        return new ManagedTenant(tenantId, tenant.Name, tenant.Slug, true, delegated);
    }

    public async Task<IReadOnlyList<ManagedProduct>> ProductsAsync(Guid actorId, Guid tenantId, CancellationToken ct)
    {
        TenantId parent = TenantId.Create(tenantId);
        List<Product> products = await DirectoryAccess.ManagedProducts(db, actorId)
            .Where(p => p.TenantId == parent).OrderBy(p => p.Name).ThenBy(p => p.Id).ToListAsync(ct);
        if (products.Count == 0 && !await DirectoryAccess.ManagedTenants(db, actorId).AnyAsync(t => t.Id == parent, ct))
        {
            throw Hidden(tenantId);
        }

        bool administrator = await DirectoryAccess.ManagedTenants(db, actorId).AnyAsync(t => t.Id == parent, ct);
        return products.Select(p => View(p, administrator)).ToList();
    }

    public async Task<ManagedProduct> CreateProductAsync(Guid actorId, Guid tenantId, DirectoryEntry entry, CancellationToken ct)
    {
        TenantId parent = TenantId.Create(tenantId);
        if (!await DirectoryAccess.ManagedTenants(db, actorId).AnyAsync(t => t.Id == parent, ct))
        {
            throw Hidden(tenantId);
        }

        DirectoryName name = new(entry.Name, entry.Slug);
        Product product = Product.Create(parent, name.Name, name.Slug);
        db.Products.Add(product);
        await SaveAsync(ct);
        return View(product);
    }

    public async Task<ManagedProduct> UpdateProductAsync(Guid actorId, Guid tenantId, Guid productId,
        DirectoryEntry entry, CancellationToken ct)
    {
        Product product = await DirectoryAccess.ManagedProducts(db, actorId).AsTracking()
            .SingleOrDefaultAsync(p => p.TenantId == TenantId.Create(tenantId) && p.Id == ProductId.Create(productId), ct)
            ?? throw Hidden(productId);
        product.Rename(new DirectoryName(entry.Name, entry.Slug));
        await SaveAsync(ct);
        return View(product, await DirectoryAccess.ManagedTenants(db, actorId).AnyAsync(t => t.Id == product.TenantId, ct));
    }

    public async Task<IReadOnlyList<SupportReview>> RequestsAsync(Guid actorId, Guid tenantId, Guid productId, CancellationToken ct)
    {
        bool isOperator = await DirectoryAccess.IsOperatorAsync(db, actorId, ct);
        TenantId tenant = TenantId.Create(tenantId);
        ProductId product = ProductId.Create(productId);
        IQueryable<Product> managed = DirectoryAccess.ManagedProducts(db, actorId);
        List<SupportRequest> rows = await db.SupportRequests
            .Where(r => r.TenantId == tenant && r.ProductId == product
                && ((isOperator && r.RequestedBy == actorId) || managed.Any(p => p.TenantId == tenant && p.Id == product)))
            .OrderByDescending(r => r.RequestedAt).ToListAsync(ct);
        return rows.Select(View).ToList();
    }

    public async Task<SupportReview> RequestAsync(Guid actorId, Guid tenantId, Guid productId, SupportReason request, CancellationToken ct)
    {
        await RequireOperatorAsync(actorId, ct);
        Product product = await db.Products.SingleOrDefaultAsync(p => p.TenantId == TenantId.Create(tenantId)
            && p.Id == ProductId.Create(productId) && p.IsActive
            && db.Tenants.Any(t => t.Id == p.TenantId && t.IsActive && t.PlatformSuspendedAt == null), ct)
            ?? throw Hidden(productId);
        SupportRequest record = SupportRequest.Request(product, actorId, request.Reason, request.ExpiresAt, time);
        db.SupportRequests.Add(record);
        await SaveAsync(ct);
        return View(record);
    }

    public async Task<SupportReview> ApproveAsync(Guid actorId, Guid tenantId, Guid productId, Guid requestId, CancellationToken ct)
    {
        IQueryable<Product> managed = DirectoryAccess.ManagedProducts(db, actorId);
        SupportRequest request = await db.SupportRequests.AsTracking()
            .SingleOrDefaultAsync(r => r.Id == requestId && r.TenantId == TenantId.Create(tenantId) && r.ProductId == ProductId.Create(productId)
                && managed.Any(p => p.Id == r.ProductId && p.TenantId == r.TenantId)
                && db.PlatformOperators.Any(o => o.UserId == r.RequestedBy)
                && db.Users.Any(u => u.Id == r.RequestedBy && u.IsActive), ct)
            ?? throw Hidden(requestId);
        request.Approve(actorId, time);
        await SaveAsync(ct);
        return View(request);
    }

    private sealed record TenantRow(TenantId Id, string Name, string Slug, bool CanManage);

    private static ManagedProduct View(Product p, bool administrator = true) =>
        new(p.Id.Value, p.TenantId.Value, p.Name, p.Slug, true, p.IsDefault, p.Enrollment, administrator);
    private static SupportReview View(SupportRequest r) =>
        new(r.Id, r.RequestedBy, r.Reason, r.RequestedAt, r.ExpiresAt, r.ApprovedBy, r.ApprovedAt);

    private async Task RequireOperatorAsync(Guid actor, CancellationToken ct)
    {
        if (!await DirectoryAccess.IsOperatorAsync(db, actor, ct))
        {
            throw new ForbiddenAccessException(IdentityErrors.OperatorRequired);
        }
    }

    private static EntityNotFoundException Hidden(Guid id) => new(IdentityErrors.DirectoryEntryNotFound, id);

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new DirectoryConflictException();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DirectoryConflictException();
        }
    }

    private sealed class DirectoryConflictException() : DomainException(IdentityErrors.DirectoryConflict);
}
