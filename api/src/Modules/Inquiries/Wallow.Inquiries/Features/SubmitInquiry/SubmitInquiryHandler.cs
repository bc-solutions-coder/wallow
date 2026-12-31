using Microsoft.Extensions.Configuration;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Mappings;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Inquiries.Messaging;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Results;
using Wolverine.Attributes;
using Wolverine.EntityFrameworkCore;

namespace Wallow.Inquiries.Application.Commands.SubmitInquiry;

[NonTransactional]
public static class SubmitInquiryHandler
{
    public static async Task<Result<InquiryDto>> HandleAsync(
        SubmitInquiryCommand command,
        InquiriesDbContext db,
        IDbContextOutbox outbox,
        IConfiguration configuration,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        Inquiry inquiry = Inquiry.Create(
            command.Name,
            command.Email,
            command.Phone,
            command.Company,
            command.SubmitterId,
            command.ProjectType,
            command.BudgetRange,
            command.Timeline,
            command.Message,
            string.Empty,
            timeProvider);

        db.Inquiries.Add(inquiry);
        // TenantSaveChangesInterceptor stamps the row at SaveChanges. Capture that
        // same scoped tenant in the integration event before entering the transaction.
        InquirySubmittedEvent message = InquirySubmittedMapper.Map(inquiry, configuration) with { TenantId = db.CurrentTenantId.Value };
        db.Notices.Add(new InquiryNotice(message.EventId, db.CurrentTenantId, inquiry.Id, message.OccurredAt,
            null, null, InquirySubmittedMapper.AudienceHash(message)));
        await InquiryEventWriter.CommitAsync(db, outbox, inquiry, message, cancellationToken);

        return Result.Success(inquiry.ToDto());
    }
}
