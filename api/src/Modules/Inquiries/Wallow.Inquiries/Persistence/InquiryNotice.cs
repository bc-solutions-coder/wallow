using Wallow.Inquiries.Domain.Identity;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Inquiries.Infrastructure.Persistence;

// A null comment identifies the original submission. Mailboxes and content stay on
// the immutable parent and comment. Preserve the account link seen by the writer.
public sealed record InquiryNotice(
    Guid Id, TenantId TenantId, InquiryId InquiryId, DateTime OccurredAt,
    InquiryCommentId? CommentId, Guid? SubmitterUserId, string? AdminAudienceHash = null) : ITenantScoped;
