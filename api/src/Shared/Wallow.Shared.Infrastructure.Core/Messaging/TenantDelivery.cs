using Wolverine;

namespace Wallow.Shared.Infrastructure.Core.Messaging;

/// <summary>Use both fields until every replayable queue supports native Wolverine tenancy.</summary>
public static class TenantDelivery
{
    public const string TenantHeader = "X-Tenant-Id";
    public const string ProductHeader = "X-Product-Id";

    public static DeliveryOptions For(Guid tenantId, Guid? productId = null)
    {
        if (tenantId == Guid.Empty || productId == Guid.Empty)
        {
            throw new ArgumentException("A delivery owner must be non-empty.");
        }

        string tenant = tenantId.ToString("D");
        DeliveryOptions options = new() { TenantId = tenant };
        options.WithHeader(TenantHeader, tenant);
        if (productId is Guid product)
        {
            options.WithHeader(ProductHeader, product.ToString("D"));
        }

        return options;
    }
}
