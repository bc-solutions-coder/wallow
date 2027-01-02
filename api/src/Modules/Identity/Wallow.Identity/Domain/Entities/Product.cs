using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Domain.Entities;

/// <summary>Product registration. Discovery and enforcement require the parent tenant as well as the product.</summary>
public sealed class Product : Entity<ProductId>
{
    public TenantId TenantId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string Slug { get; private set; } = string.Empty;
    public bool IsActive { get; private set; }
    public bool IsDefault { get; private set; }

    public string Enrollment { get; private set; } = "invite";

    private Product() { }

    public void ChangeEnrollment(string mode)
    {
        if (mode is not ("invite" or "public" or "members" or "approval"))
        {
            throw new BusinessRuleException(Errors.IdentityErrors.InvalidEnrollment);
        }

        Enrollment = mode;
    }

    public void Rename(DirectoryName entry)
    {
        Name = entry.Name;
        Slug = entry.Slug;
    }

    public static Product CreateDefault(TenantId tenantId)
    {
        Product product = Create(tenantId, "Default", "default");
        product.IsDefault = true;
        return product;
    }

    public static Product Create(TenantId tenantId, string name, string slug)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(tenantId, default);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        return new Product
        {
            Id = ProductId.New(),
            TenantId = tenantId,
            Name = name.Trim(),
            Slug = slug.Trim().ToLowerInvariant(),
            IsActive = true
        };
    }
}
