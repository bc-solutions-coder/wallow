using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Persistence.Configurations;

public sealed class ProductAdmissionConfiguration : IEntityTypeConfiguration<ProductAdmission>
{
    public void Configure(EntityTypeBuilder<ProductAdmission> builder)
    {
        builder.ToTable("product_admissions");
        builder.HasKey(e => new { e.TenantId, e.ProductId, e.UserId, e.Role });
        builder.Property(e => e.TenantId).HasColumnName("tenant_id").HasConversion(id => id.Value, value => TenantId.Create(value));
        builder.Property(e => e.ProductId).HasColumnName("product_id").HasConversion(id => id.Value, value => ProductId.Create(value));
        builder.Property(e => e.UserId).HasColumnName("user_id");
        builder.Property(e => e.Role).HasColumnName("role").HasMaxLength(64);
        builder.Property(e => e.GrantedBy).HasColumnName("granted_by");
        builder.Property(e => e.GrantedAt).HasColumnName("granted_at");
        builder.HasOne<Product>().WithMany()
            .HasForeignKey(e => new { e.TenantId, e.ProductId })
            .HasPrincipalKey(e => new { e.TenantId, e.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Membership>().WithMany()
            .HasForeignKey(e => new { e.TenantId, e.UserId })
            .HasPrincipalKey(e => new { e.TenantId, e.UserId })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
