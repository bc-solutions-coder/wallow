using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Domain.Entities;

/// <summary>A pending request confers no membership or authority.</summary>
public sealed class ProductJoinRequest
{
    public TenantId TenantId { get; private set; }
    public ProductId ProductId { get; private set; }
    public Guid UserId { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }

    private ProductJoinRequest() { }

    public static ProductJoinRequest Create(Product product, Guid actorId, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(time);
        return new ProductJoinRequest
        {
            TenantId = product.TenantId,
            ProductId = product.Id,
            UserId = actorId,
            RequestedAt = time.GetUtcNow()
        };
    }
}
