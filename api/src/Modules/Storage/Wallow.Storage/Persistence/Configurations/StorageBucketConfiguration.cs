using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Shared.Kernel.Identity;
using Wallow.Storage.Domain.Entities;
using Wallow.Storage.Domain.Identity;

namespace Wallow.Storage.Infrastructure.Persistence.Configurations;

public sealed class StorageBucketConfiguration : IEntityTypeConfiguration<StorageBucket>
{
    public void Configure(EntityTypeBuilder<StorageBucket> builder)
    {
        builder.ToTable("buckets", table =>
        {
            table.HasCheckConstraint("ck_buckets_partition",
                "partition_id = COALESCE(product_id, '00000000-0000-0000-0000-000000000000') AND (product_id IS NULL OR product_id <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("ck_buckets_subject",
                "(access = 'Public' AND owner_subject = '') OR (access = 'Private' AND (owner_subject LIKE 'user:%' OR owner_subject LIKE 'machine:%'))");
        });

        builder.Property(e => e.ProductId).HasColumnName("product_id").IsConcurrencyToken();
        builder.Property(e => e.PartitionId).HasColumnName("partition_id").IsRequired();
        builder.Property(e => e.OwnerSubject).HasColumnName("owner_subject").IsRequired().HasMaxLength(44).IsConcurrencyToken();

        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id)
            .HasConversion(new StronglyTypedIdConverter<StorageBucketId>())
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(b => b.TenantId)
            .HasConversion(id => id.Value, value => TenantId.Create(value))
            .HasColumnName("tenant_id")
            .IsRequired();

        builder.Property(b => b.Name)
            .HasColumnName("name")
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(b => b.Description)
            .HasColumnName("description")
            .HasMaxLength(500);

        builder.Property(b => b.Access)
            .HasColumnName("access")
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(b => b.MaxFileSizeBytes)
            .HasColumnName("max_file_size_bytes")
            .IsRequired();

        builder.Property(b => b.AllowedContentTypes)
            .HasColumnName("allowed_content_types")
            .HasColumnType("jsonb");

        builder.OwnsOne(b => b.Retention, retention =>
        {
            retention.Property(r => r.Days)
                .HasColumnName("retention_days")
                .IsRequired();
            retention.Property(r => r.Action)
                .HasColumnName("retention_action")
                .HasConversion<string>()
                .HasMaxLength(20)
                .IsRequired();
        });

        builder.Property(b => b.Versioning)
            .HasColumnName("versioning")
            .IsRequired();

        builder.Property(b => b.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.HasIndex(b => b.TenantId);
        builder.HasIndex(b => new { b.TenantId, b.PartitionId, b.Name }).IsUnique().HasDatabaseName("ix_storage_buckets_partition_name");
    }
}
