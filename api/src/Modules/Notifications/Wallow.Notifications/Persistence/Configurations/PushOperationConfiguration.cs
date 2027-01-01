using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Identity;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Infrastructure.Persistence.Configurations;

internal sealed class PushOperationConfiguration : IEntityTypeConfiguration<PushOperation>
{
    public const string Key = "pk_push_operations";

    public void Configure(EntityTypeBuilder<PushOperation> builder)
    {
        builder.ToTable("push_operations");
        builder.HasKey(e => new { e.TenantId, e.SourceId }).HasName(Key);
        builder.Property(e => e.TenantId).HasColumnName("tenant_id")
            .HasConversion(id => id.Value, value => TenantId.Create(value));
        builder.Property(e => e.SourceId).HasColumnName("source_id").ValueGeneratedNever();
        builder.Property(e => e.RecipientId).HasColumnName("recipient_id")
            .HasConversion(id => id.Value, value => UserId.Create(value));
        builder.Property(e => e.NotificationType).HasColumnName("notification_type").HasMaxLength(100);
        builder.Property(e => e.CreatedAt).HasColumnName("created_at");
        builder.Property(e => e.WebKeysUnavailable).HasColumnName("web_keys_unavailable");
        builder.Property(e => e.ProtectedPayload).HasColumnName("protected_payload");
        builder.Property(e => e.Outcome).HasColumnName("outcome").HasConversion<string>().HasMaxLength(24);
        builder.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
    }
}

internal sealed class PushDeliveryConfiguration : IEntityTypeConfiguration<PushDelivery>
{
    public void Configure(EntityTypeBuilder<PushDelivery> builder)
    {
        builder.ToTable("push_deliveries");
        builder.HasKey(e => new { e.TenantId, e.SourceId, e.RegistrationId });
        builder.HasOne<PushOperation>().WithMany().HasForeignKey(e => new { e.TenantId, e.SourceId });
        builder.Property(e => e.TenantId).HasColumnName("tenant_id")
            .HasConversion(id => id.Value, value => TenantId.Create(value));
        builder.Property(e => e.SourceId).HasColumnName("source_id").ValueGeneratedNever();
        builder.Property(e => e.RegistrationId).HasColumnName("registration_id")
            .HasConversion(new StronglyTypedIdConverter<DeviceRegistrationId>()).ValueGeneratedNever();
        builder.Property(e => e.Generation).HasColumnName("generation");
        builder.Property(e => e.Platform).HasColumnName("platform").HasConversion<string>().HasMaxLength(50);
        builder.Property(e => e.ExpiresAt).HasColumnName("expires_at");
        builder.Property(e => e.RouteRevision).HasColumnName("route_revision").HasMaxLength(64);
        builder.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(24);
        builder.Property(e => e.Reason).HasColumnName("reason").HasMaxLength(100);
        builder.Property(e => e.DueAt).HasColumnName("due_at");
        builder.Property(e => e.AttemptedAt).HasColumnName("attempted_at");
        builder.Property(e => e.Attempts).HasColumnName("attempts");
        builder.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasIndex(e => new { e.DueAt, e.TenantId }).HasFilter("due_at IS NOT NULL").HasDatabaseName("ix_push_deliveries_due");
    }
}
