using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Inquiries.Infrastructure.Persistence.Configurations;

public sealed class InquiryNoticeConfiguration : IEntityTypeConfiguration<InquiryNotice>
{
    public void Configure(EntityTypeBuilder<InquiryNotice> builder)
    {
        builder.ToTable("notices");
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(n => n.TenantId).HasColumnName("tenant_id").HasConversion(new StronglyTypedIdConverter<TenantId>());
        builder.Property(n => n.InquiryId).HasColumnName("inquiry_id").HasConversion(new StronglyTypedIdConverter<InquiryId>());
        builder.Property(n => n.CommentId).HasColumnName("comment_id").HasConversion(new StronglyTypedIdConverter<InquiryCommentId>());
        builder.Property(n => n.SubmitterUserId).HasColumnName("submitter_user_id");
        builder.Property(n => n.AdminAudienceHash).HasColumnName("admin_audience_hash").HasMaxLength(64);
        // Preserve the complete event timestamp even when the database stores microseconds.
        builder.Property(n => n.OccurredAt).HasColumnName("occurred_at_ticks")
            .HasConversion(value => value.Ticks, ticks => new DateTime(ticks, DateTimeKind.Utc));
        builder.HasOne<Inquiry>().WithMany().HasForeignKey(n => n.InquiryId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<InquiryComment>().WithMany().HasForeignKey(n => n.CommentId).OnDelete(DeleteBehavior.Cascade);
    }
}
