using Wallow.Shared.Contracts.Inquiries;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wolverine;

namespace Wallow.Notifications.Application.EventHandlers;

public sealed class InquiryStatusAudience(ITenantContext tenant, IEnumerable<IInquiryStatusReader> readers)
{
    public async Task<bool> IsAuthorizedAsync(InquiryStatusChangedEvent message, Envelope envelope, CancellationToken ct)
    {
        if (ReaderFor(message.TenantId, message.InquiryId, message.EventId, envelope) is not { } reader ||
            string.IsNullOrWhiteSpace(message.SubmitterEmail) ||
            message.SubmitterId is not null && (!Guid.TryParse(message.SubmitterId, out Guid user) || user == Guid.Empty))
        {
            return false;
        }
        InquiryStatusReceipt? receipt = await reader.FindAsync(message.TenantId, message.EventId, ct);
        return receipt?.Transition == message;
    }

    public async Task<bool> IsAuthorizedAsync(InquiryCommentAddedEvent message, Envelope envelope, CancellationToken ct)
    {
        if (ReaderFor(message.TenantId, message.InquiryId, message.EventId, envelope) is not { } reader ||
            message.InquiryCommentId == Guid.Empty || message.SubmitterUserId == Guid.Empty)
        {
            return false;
        }
        InquiryCommentReceipt? receipt = await reader.FindCommentAsync(message.TenantId, message.EventId, ct);
        return receipt?.Transition == message;
    }

    public async Task<bool> IsAuthorizedAsync(InquirySubmittedEvent message, Envelope envelope, CancellationToken ct)
    {
        if (ReaderFor(message.TenantId, message.InquiryId, message.EventId, envelope) is not { } reader ||
            message.AdminUserIds is null || message.AdminUserIds.Contains(Guid.Empty))
        {
            return false;
        }
        InquirySubmittedEvent? receipt = await reader.FindSubmissionAsync(message.TenantId, message.EventId, ct);
        // Record equality compares list instances. Check the configured recipients by value.
        return receipt is not null && message.AdminUserIds.SequenceEqual(receipt.AdminUserIds) &&
            (message with { AdminUserIds = receipt.AdminUserIds }) == receipt;
    }

    private IInquiryStatusReader? ReaderFor(Guid tenantId, Guid inquiryId, Guid eventId, Envelope envelope)
    {
        if (!tenant.IsResolved || tenant.TenantId == default || tenant.TenantId == TenantId.Platform ||
            tenant.TenantId.Value != tenantId || inquiryId == Guid.Empty || eventId == Guid.Empty ||
            !envelope.Headers.TryGetValue("X-Tenant-Id", out string? header) ||
            !Guid.TryParse(header, out Guid source) || source != tenantId)
        {
            return null;
        }
        return readers.SingleOrDefault();
    }
}
