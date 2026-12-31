using Wallow.Inquiries.Domain.Identity;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Inquiries.Infrastructure.Persistence;

// The inquiry's submitted mailbox is immutable. Keep the link at transition time
// separately so a later account link can veto delivery but cannot change the audience.
public sealed record InquiryTransition(
    Guid Id, TenantId TenantId, InquiryId InquiryId, string OldStatus, string NewStatus,
    DateTime ChangedAt, string? SubmitterId) : ITenantScoped;
