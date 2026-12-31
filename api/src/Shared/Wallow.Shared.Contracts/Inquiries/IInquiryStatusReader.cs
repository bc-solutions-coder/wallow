using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Shared.Contracts.Inquiries;

public sealed record InquiryStatusReceipt(InquiryStatusChangedEvent Transition, string? CurrentSubmitterId);

/// <summary>Reads a committed transition and the current account link in the owning tenant.</summary>
public interface IInquiryStatusReader
{
    Task<InquiryStatusReceipt?> FindAsync(Guid tenantId, Guid transitionId, CancellationToken cancellationToken);
}
