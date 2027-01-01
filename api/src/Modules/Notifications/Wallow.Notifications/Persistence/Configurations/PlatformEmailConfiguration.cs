using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Notifications.Domain.Channels.Email.Entities;

namespace Wallow.Notifications.Infrastructure.Persistence.Configurations;

public sealed class PlatformEmailConfiguration : IEntityTypeConfiguration<PlatformEmail>
{
    public void Configure(EntityTypeBuilder<PlatformEmail> builder)
    {
        builder.ToTable("platform_email_messages");
        builder.Property<DateTimeOffset>("QueuedAt").HasColumnName("queued_at").HasDefaultValueSql("CURRENT_TIMESTAMP");
        builder.HasKey(e => e.OperationId).HasName("pk_platform_email_messages");
        builder.Property(e => e.OperationId).HasColumnName("operation_id").ValueGeneratedNever();
        builder.Property(e => e.ProtectedDestination).HasColumnName("protected_destination");
        builder.Property(e => e.ExpiresAt).HasColumnName("expires_at");
        builder.Property(e => e.RouteRevision).HasColumnName("route_revision").HasMaxLength(64);
        builder.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(24);
        builder.Property(e => e.DueAt).HasColumnName("due_at");
        builder.Property(e => e.AttemptedAt).HasColumnName("attempted_at");
        builder.Property(e => e.RetryCount).HasColumnName("retry_count");
        builder.Property(e => e.FailureReason).HasColumnName("failure_reason").HasMaxLength(100);
        builder.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasIndex(e => e.DueAt).HasFilter("due_at IS NOT NULL").HasDatabaseName("ix_platform_email_due");
    }
}
