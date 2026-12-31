using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Infrastructure.Persistence.Configurations;

public sealed class EmailOperationConfiguration : IEntityTypeConfiguration<EmailOperation>
{
    public const string SourceIndex = "ux_email_operation_source";

    public void Configure(EntityTypeBuilder<EmailOperation> builder)
    {
        builder.ToTable("email_operations");
        builder.HasKey(e => new { e.TenantId, e.Id });
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(e => e.TenantId).HasColumnName("tenant_id")
            .HasConversion(id => id.Value, value => TenantId.Create(value));
        builder.Property(e => e.SourceId).HasColumnName("source_id");
        builder.Property(e => e.Purpose).HasColumnName("purpose").HasMaxLength(100);
        builder.Property(e => e.OccurredAt).HasColumnName("occurred_at");
        builder.HasIndex(e => new { e.TenantId, e.SourceId, e.Purpose }).IsUnique().HasDatabaseName(SourceIndex);
    }
}
