using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Interfaces;
using Wallow.Inquiries.Application.Mappings;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Errors;
using Wallow.Inquiries.Domain.Events;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Inquiries.Application.Commands.UpdateInquiryStatus;

public static class UpdateInquiryStatusHandler
{
    public static async Task<Result<InquiryDto>> HandleAsync(
        UpdateInquiryStatusCommand command,
        IInquiryRepository inquiryRepository,
        IInquiryStatusOutbox outbox,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        InquiryId inquiryId = InquiryId.Create(command.InquiryId);
        Inquiry? inquiry = await inquiryRepository.GetByIdAsync(inquiryId, cancellationToken);

        if (inquiry is null)
        {
            return Result.Failure<InquiryDto>(InquiriesErrors.InquiryNotFound);
        }

        InquiryStatusChangedDomainEvent change = inquiry.TransitionTo(command.NewStatus, timeProvider);
        DateTime changedAt = inquiry.UpdatedAt!.Value;
        InquiryStatusChangedEvent message = new()
        {
            EventId = change.EventId,
            TenantId = inquiry.TenantId.Value,
            InquiryId = change.InquiryId,
            OldStatus = change.OldStatus,
            NewStatus = change.NewStatus,
            OccurredAt = changedAt,
            ChangedAt = changedAt,
            SubmitterId = inquiry.SubmitterId,
            SubmitterEmail = inquiry.Email
        };

        return await outbox.TryCommitAsync(message, cancellationToken)
            ? Result.Success(inquiry.ToDto())
            : Result.Failure<InquiryDto>(InquiriesErrors.StatusConflict);
    }
}
