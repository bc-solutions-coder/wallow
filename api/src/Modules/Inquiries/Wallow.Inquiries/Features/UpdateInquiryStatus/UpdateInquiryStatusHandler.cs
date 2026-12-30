using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Mappings;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Domain.Errors;
using Wallow.Inquiries.Domain.Exceptions;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Inquiries.Messaging;
using Wallow.Shared.Kernel.Domain;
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

        InquiryStatus originalStatus = inquiry.Status;
        inquiry.TransitionTo(command.NewStatus, timeProvider);
        await InquiryEventWriter.CommitAsync(
            db, outbox, inquiry, InquiryStatusChangedMapper.Map(inquiry), cancellationToken, beforeSave: VerifyStatusAsync);

        return Result.Success(inquiry.ToDto());

        async Task VerifyStatusAsync(CancellationToken ct)
        {
            // Each retry must see the committed status and hold its row lock through the outbox commit.
            InquiryStatus? current = await db.Inquiries
                .FromSql($"""
                    SELECT * FROM inquiries.inquiries
                    WHERE tenant_id = {db.CurrentTenantId.Value} AND id = {inquiryId.Value}
                    FOR UPDATE
                    """)
                .AsNoTracking()
                .Select(row => (InquiryStatus?)row.Status)
                .SingleOrDefaultAsync(ct);

            if (current is null)
            {
                throw new EntityNotFoundException(InquiriesErrors.InquiryNotFound, inquiryId.Value);
            }

            if (current.Value != originalStatus)
            {
                throw new InvalidInquiryStatusTransitionException(current.Value.ToString(), command.NewStatus.ToString());
            }
        }
    }
}
