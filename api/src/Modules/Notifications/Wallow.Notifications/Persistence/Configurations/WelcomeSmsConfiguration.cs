using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Infrastructure.Persistence.Configurations;

internal sealed class WelcomeSmsConfiguration : IEntityTypeConfiguration<WelcomeSms>
{
    public const string Key = "pk_welcome_sms";

    public void Configure(EntityTypeBuilder<WelcomeSms> builder)
    {
        builder.ToTable("welcome_sms");
        builder.Property<DateTimeOffset>("QueuedAt").HasColumnName("queued_at").HasDefaultValueSql("CURRENT_TIMESTAMP");
        builder.HasKey(e => new { e.TenantId, e.EventId }).HasName(Key);
        builder.Property(e => e.TenantId).HasColumnName("tenant_id")
            .HasConversion(id => id.Value, value => TenantId.Create(value));
        builder.Property(e => e.EventId).HasColumnName("event_id").ValueGeneratedNever();
        builder.Property(e => e.ExpiresAt).HasColumnName("expires_at");
        builder.Property(e => e.ProtectedPayload).HasColumnName("protected_payload");
        builder.Property(e => e.RouteRevision).HasColumnName("route_revision").HasMaxLength(64);
        builder.Property(e => e.Segments).HasColumnName("segments");
        builder.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(24);
        builder.Property(e => e.Reason).HasColumnName("reason").HasMaxLength(100);
        builder.Property(e => e.DueAt).HasColumnName("due_at");
        builder.Property(e => e.AttemptedAt).HasColumnName("attempted_at");
        builder.Property(e => e.Attempts).HasColumnName("attempts");
        builder.Property(e => e.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasIndex(e => new { e.TenantId, e.DueAt }).HasFilter("due_at IS NOT NULL").HasDatabaseName("ix_welcome_sms_due");
    }
}

internal sealed class SmsBudgetConfiguration : IEntityTypeConfiguration<SmsBudget>
{
    public const string Key = "pk_sms_budgets";

    public void Configure(EntityTypeBuilder<SmsBudget> builder)
    {
        builder.ToTable("sms_budgets");
        builder.HasKey(e => new { e.TenantId, e.Day }).HasName(Key);
        builder.Property(e => e.TenantId).HasColumnName("tenant_id")
            .HasConversion(id => id.Value, value => TenantId.Create(value));
        builder.Property(e => e.Day).HasColumnName("day");
        builder.Property(e => e.Reserved).HasColumnName("reserved").IsConcurrencyToken();
    }
}
