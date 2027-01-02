namespace Wallow.Identity.Application.Interfaces;

public sealed record DirectoryEntry(string Name, string Slug);
public sealed record ManagedTenant(Guid Id, string Name, string Slug, bool CanEdit, bool CanManageProducts);
public sealed record TenantDirectoryView(bool IsOperator, IReadOnlyList<ManagedTenant> Tenants);
public sealed record ManagedProduct(Guid Id, Guid TenantId, string Name, string Slug, bool CanEdit, bool IsDefault, string Enrollment, bool CanGrantAdministration);
public sealed record SupportReason(string Reason, DateTimeOffset ExpiresAt);
public sealed record SupportReview(Guid Id, Guid RequestedBy, string Reason, DateTimeOffset RequestedAt,
    DateTimeOffset ExpiresAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt);

public interface IManagementDirectory
{
    Task<TenantDirectoryView> TenantsAsync(Guid actorId, CancellationToken ct);
    Task<ManagedTenant> CreateTenantAsync(Guid actorId, DirectoryEntry entry, CancellationToken ct);
    Task<ManagedTenant> UpdateTenantAsync(Guid actorId, Guid tenantId, DirectoryEntry entry, CancellationToken ct);
    Task<IReadOnlyList<ManagedProduct>> ProductsAsync(Guid actorId, Guid tenantId, CancellationToken ct);
    Task<ManagedProduct> CreateProductAsync(Guid actorId, Guid tenantId, DirectoryEntry entry, CancellationToken ct);
    Task<ManagedProduct> UpdateProductAsync(Guid actorId, Guid tenantId, Guid productId, DirectoryEntry entry, CancellationToken ct);
    Task<IReadOnlyList<SupportReview>> RequestsAsync(Guid actorId, Guid tenantId, Guid productId, CancellationToken ct);
    Task<SupportReview> RequestAsync(Guid actorId, Guid tenantId, Guid productId, SupportReason request, CancellationToken ct);
    Task<SupportReview> ApproveAsync(Guid actorId, Guid tenantId, Guid productId, Guid requestId, CancellationToken ct);
}
