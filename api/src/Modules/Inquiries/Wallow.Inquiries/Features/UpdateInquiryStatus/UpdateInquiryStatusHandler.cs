using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Mappings;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Errors;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Inquiries.Messaging;
using Wallow.Shared.Kernel.Results;
using Wolverine.Attributes;
using Wolverine.EntityFrameworkCore;

namespace Wallow.Inquiries.Application.Commands.UpdateInquiryStatus;

[NonTransactional]
public static class UpdateInquiryStatusHandler
{
    public static async Task<Result<InquiryDto>> HandleAsync(
        UpdateInquiryStatusCommand command,
        InquiriesDbContext db,
        IDbContextOutbox outbox,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        InquiryId inquiryId = InquiryId.Create(command.InquiryId);
        Inquiry? inquiry = await db.Inquiries.AsTracking().SingleOrDefaultAsync(row => row.Id == inquiryId, cancellationToken);

        if (inquiry is null)
        {
            return Result.Failure<InquiryDto>(InquiriesErrors.InquiryNotFound);
        }

        inquiry.TransitionTo(command.NewStatus, timeProvider);
        await InquiryEventWriter.CommitAsync(db, outbox, inquiry, InquiryStatusChangedMapper.Map(inquiry), cancellationToken);

        return Result.Success(inquiry.ToDto());
    }
}
