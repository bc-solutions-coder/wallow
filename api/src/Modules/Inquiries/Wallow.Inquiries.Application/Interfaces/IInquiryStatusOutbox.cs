using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Inquiries.Application.Interfaces;

public interface IInquiryStatusOutbox
{
    Task<bool> TryCommitAsync(InquiryStatusChangedEvent message, CancellationToken cancellationToken);
}
