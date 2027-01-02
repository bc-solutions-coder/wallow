using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Identity.Domain.Entities;
using Wallow.Identity.Domain.Identity;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Persistence.Configurations;

public sealed class RegisteredClientConfiguration : IEntityTypeConfiguration<RegisteredClient>
{
    public void Configure(EntityTypeBuilder<RegisteredClient> builder)
    {
        builder.ToTable("registered_clients");

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id)
            .HasConversion(
                id => id.Value,
                value => RegisteredClientId.Create(value))
            .HasColumnName("id");

        builder.Property(e => e.ClientId)
            .HasColumnName("client_id")
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(e => e.TenantId).HasConversion(id => id.Value, value => TenantId.Create(value)).HasColumnName("tenant_id");
        builder.Property(e => e.ProductId).HasConversion(id => id.Value, value => ProductId.Create(value)).HasColumnName("product_id");
        builder.HasOne<Product>().WithMany()
            .HasForeignKey(e => new { e.TenantId, e.ProductId })
            .HasPrincipalKey(e => new { e.TenantId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(e => e.Name)
            .HasColumnName("name")
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(e => e.Kind)
            .HasColumnName("kind")
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(e => e.Status)
            .HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(e => e.CreatedByUserId)
            .HasColumnName("created_by_user_id")
            .IsRequired();

        builder.Property(e => e.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.Property(e => e.LastUsedAt)
            .HasColumnName("last_used_at");

        builder.Property(e => e.LastRotatedByUserId)
            .HasColumnName("last_rotated_by_user_id");

        builder.Property(e => e.LastRotatedAt)
            .HasColumnName("last_rotated_at");

        builder.Property(e => e.PlatformSuspendedAt)
            .HasColumnName("platform_suspended_at");

        builder.Property(e => e.PlatformSuspendedBy)
            .HasColumnName("platform_suspended_by");

        builder.Property(e => e.PlatformSuspensionReason)
            .HasColumnName("platform_suspension_reason")
            .HasMaxLength(1000);

        builder.HasIndex(e => e.ClientId).IsUnique();
    }
}
