using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Inquiries.Infrastructure.Persistence.Configurations;

public sealed class InquiryTransitionConfiguration : IEntityTypeConfiguration<InquiryTransition>
{
    public void Configure(EntityTypeBuilder<InquiryTransition> builder)
    {
        builder.ToTable("status_transitions");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(t => t.TenantId).HasColumnName("tenant_id").HasConversion(new StronglyTypedIdConverter<TenantId>());
        builder.Property(t => t.InquiryId).HasColumnName("inquiry_id").HasConversion(new StronglyTypedIdConverter<InquiryId>());
        builder.Property(t => t.OldStatus).HasColumnName("old_status").HasMaxLength(32);
        builder.Property(t => t.NewStatus).HasColumnName("new_status").HasMaxLength(32);
        builder.Property(t => t.ChangedAt).HasColumnName("changed_at");
        builder.Property(t => t.SubmitterId).HasColumnName("submitter_id").HasMaxLength(200);
        builder.HasOne<Inquiry>().WithMany().HasForeignKey(t => t.InquiryId).OnDelete(DeleteBehavior.Cascade);
    }
}
