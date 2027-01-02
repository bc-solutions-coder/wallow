using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Domain.Entities;

/// <summary>One explicit grant. Removing membership in a tenant removes all of that member's grants there.</summary>
public sealed class ProductAdmission
{
    public TenantId TenantId { get; private set; }
    public ProductId ProductId { get; private set; }
    public Guid UserId { get; private set; }
    public string Role { get; private set; } = string.Empty;
    public Guid GrantedBy { get; private set; }
    public DateTimeOffset GrantedAt { get; private set; }

    private ProductAdmission() { }

    public static ProductAdmission Grant(Product product, Membership membership, string role, Guid actorId, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(membership);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        if (!product.IsActive || !membership.IsActive || product.TenantId != membership.TenantId)
        {
            throw new InvalidOperationException("Grant requires an active product and active membership of the owning tenant.");
        }

        return new ProductAdmission
        {
            TenantId = product.TenantId,
            ProductId = product.Id,
            UserId = membership.UserId,
            Role = role,
            GrantedBy = actorId,
            GrantedAt = time.GetUtcNow()
        };
    }
}
