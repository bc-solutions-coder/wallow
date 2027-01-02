using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Identity.Domain.Entities;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Identity.Infrastructure.Persistence.Configurations;

public sealed class InstallationConfiguration : IEntityTypeConfiguration<Installation>
{
    public void Configure(EntityTypeBuilder<Installation> builder)
    {
        builder.ToTable("installation", t => t.HasCheckConstraint("ck_single_installation", "id = 1"));
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(e => e.DefaultTenantId)
            .HasColumnName("default_tenant_id").HasConversion(id => id.Value, id => TenantId.Create(id));
        builder.Property(e => e.SeedName).HasColumnName("seed_name").HasMaxLength(256);
        builder.Property(e => e.InstalledAt).HasColumnName("installed_at");
        builder.HasOne<Tenant>().WithMany().HasForeignKey(e => e.DefaultTenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
