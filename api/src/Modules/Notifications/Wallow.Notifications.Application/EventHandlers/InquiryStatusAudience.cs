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
        if (!tenant.IsResolved || tenant.TenantId == default || tenant.TenantId == TenantId.Platform ||
            tenant.TenantId.Value != message.TenantId || message.InquiryId == Guid.Empty || message.EventId == Guid.Empty ||
            !envelope.Headers.TryGetValue("X-Tenant-Id", out string? header) ||
            !Guid.TryParse(header, out Guid source) || source != message.TenantId ||
            string.IsNullOrWhiteSpace(message.SubmitterEmail) ||
            message.SubmitterId is not null && (!Guid.TryParse(message.SubmitterId, out Guid user) || user == Guid.Empty) ||
            readers.SingleOrDefault() is not { } reader)
        {
            return false;
        }

        InquiryStatusReceipt? receipt = await reader.FindAsync(source, message.EventId, ct);
        return receipt?.Transition == message;
    }
}
