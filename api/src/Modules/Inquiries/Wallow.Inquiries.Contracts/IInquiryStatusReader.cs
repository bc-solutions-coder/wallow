using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Shared.Contracts.Inquiries;

public sealed record InquiryStatusReceipt(InquiryStatusChangedEvent Transition, string? CurrentSubmitterId);

public sealed record InquiryCommentReceipt(InquiryCommentAddedEvent Transition, string? CurrentSubmitterId);

/// <summary>Reads committed notification facts and the current account link in the owning tenant.</summary>
public interface IInquiryStatusReader
{
    Task<InquirySubmittedEvent?> FindSubmissionAsync(Guid tenantId, Guid eventId, CancellationToken cancellationToken);
    Task<InquiryCommentReceipt?> FindCommentAsync(Guid tenantId, Guid transitionId, CancellationToken cancellationToken);
    Task<InquiryStatusReceipt?> FindAsync(Guid tenantId, Guid transitionId, CancellationToken cancellationToken);
}
