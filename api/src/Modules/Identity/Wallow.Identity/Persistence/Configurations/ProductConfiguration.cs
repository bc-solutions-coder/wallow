using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Persistence.Configurations;

public sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products", table =>
            table.HasCheckConstraint("ck_product_distinct_id", "tenant_id <> id"));
        builder.HasKey(e => e.Id);
        builder.HasAlternateKey(e => new { e.TenantId, e.Id });
        builder.Property(e => e.Id).HasColumnName("id").HasConversion(id => id.Value, value => ProductId.Create(value));
        builder.Property(e => e.TenantId).HasColumnName("tenant_id").HasConversion(id => id.Value, value => TenantId.Create(value));
        builder.Property(e => e.Name).HasColumnName("name").HasMaxLength(256);
        builder.Property(e => e.Slug).HasColumnName("slug").HasMaxLength(256);
        builder.Property(e => e.Enrollment).HasColumnName("enrollment").HasMaxLength(16).HasDefaultValue("invite").IsConcurrencyToken();
        builder.Property(e => e.IsActive).HasColumnName("is_active");
        builder.Property(e => e.IsDefault).HasColumnName("is_default");
        builder.HasOne<Tenant>().WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(e => new { e.TenantId, e.Slug }).IsUnique();
        builder.HasIndex(e => e.TenantId).HasFilter("is_default").IsUnique();
    }
}
