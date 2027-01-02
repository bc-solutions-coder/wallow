using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Persistence.Configurations;

public sealed class ProductJoinRequestConfiguration : IEntityTypeConfiguration<ProductJoinRequest>
{
    public void Configure(EntityTypeBuilder<ProductJoinRequest> builder)
    {
        builder.ToTable("product_join_requests");
        builder.HasKey(e => new { e.TenantId, e.ProductId, e.UserId });
        builder.Property(e => e.TenantId).HasColumnName("tenant_id").HasConversion(id => id.Value, value => TenantId.Create(value));
        builder.Property(e => e.ProductId).HasColumnName("product_id").HasConversion(id => id.Value, value => ProductId.Create(value));
        builder.Property(e => e.UserId).HasColumnName("user_id");
        builder.Property(e => e.RequestedAt).HasColumnName("requested_at").IsConcurrencyToken();
        builder.HasOne<Product>().WithMany().HasForeignKey(e => new { e.TenantId, e.ProductId })
            .HasPrincipalKey(e => new { e.TenantId, e.Id }).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<WallowUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
