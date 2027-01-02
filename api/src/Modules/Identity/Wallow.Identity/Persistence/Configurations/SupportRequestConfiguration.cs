using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Persistence.Configurations;

public sealed class SupportRequestConfiguration : IEntityTypeConfiguration<SupportRequest>
{
    public void Configure(EntityTypeBuilder<SupportRequest> builder)
    {
        builder.ToTable("support_requests", table =>
            table.HasCheckConstraint("ck_support_review",
                "requested_at < expires_at AND btrim(reason) <> '' AND ((approved_at IS NULL AND approved_by IS NULL) " +
                "OR (approved_by IS NOT NULL AND approved_at IS NOT NULL AND approved_by <> requested_by AND approved_at < expires_at))"));
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasColumnName("id");
        builder.Property(r => r.TenantId).HasColumnName("tenant_id").HasConversion(id => id.Value, id => TenantId.Create(id));
        builder.Property(r => r.ProductId).HasColumnName("product_id").HasConversion(id => id.Value, id => ProductId.Create(id));
        builder.Property(r => r.RequestedBy).HasColumnName("requested_by");
        builder.Property(r => r.RequestedAt).HasColumnName("requested_at");
        builder.Property(r => r.Reason).HasColumnName("reason").HasMaxLength(1000);
        builder.Property(r => r.ExpiresAt).HasColumnName("expires_at");
        builder.Property(r => r.ApprovedBy).HasColumnName("approved_by").IsConcurrencyToken();
        builder.Property(r => r.ApprovedAt).HasColumnName("approved_at");
        builder.HasOne<Product>().WithMany()
            .HasForeignKey(r => new { r.TenantId, r.ProductId })
            .HasPrincipalKey(p => new { p.TenantId, p.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
