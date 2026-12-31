using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Mappings;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Domain.Errors;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Inquiries.Messaging;
using Wallow.Shared.Contracts.Inquiries.Events;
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
        InquiryStatusChangedEvent message = InquiryStatusChangedMapper.Map(inquiry);
        db.StatusTransitions.Add(new InquiryTransition(message.EventId, inquiry.TenantId, inquiry.Id,
            message.OldStatus, message.NewStatus, message.ChangedAt, message.SubmitterId));
        try
        {
            await InquiryEventWriter.CommitAsync(
                db, outbox, inquiry, message, cancellationToken, lockAndGetTransactionId: VerifyStatusAsync);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<InquiryDto>(InquiriesErrors.StatusConflict);
        }

        return Result.Success(inquiry.ToDto());

        async Task<string?> VerifyStatusAsync(CancellationToken ct)
        {
            // Each retry must see the committed status and hold its row lock through the outbox commit.
            LockedInquiry? current = db.Database.IsNpgsql()
                ? await db.Database.SqlQuery<LockedInquiry>($"""
                    SELECT status AS "Status", pg_current_xact_id()::text AS "TransactionId"
                    FROM inquiries.inquiries
                    WHERE tenant_id = {db.CurrentTenantId.Value} AND id = {inquiryId.Value}
                    FOR UPDATE
                    """).SingleOrDefaultAsync(ct)
                : await db.Inquiries.AsNoTracking()
                    .Where(row => row.Id == inquiryId)
                    .Select(row => new LockedInquiry(row.Status, null))
                    .SingleOrDefaultAsync(ct);

            if (current is null)
            {
                throw new EntityNotFoundException(InquiriesErrors.InquiryNotFound, inquiryId.Value);
            }

            if (current.Status != originalStatus)
            {
                throw new DbUpdateConcurrencyException("The inquiry status changed during this request.");
            }

            return current.TransactionId;
        }
    }

    private sealed record LockedInquiry(InquiryStatus Status, string? TransactionId);
}
