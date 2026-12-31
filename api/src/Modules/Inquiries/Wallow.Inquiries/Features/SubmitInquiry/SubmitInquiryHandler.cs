using Microsoft.Extensions.Configuration;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Mappings;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Inquiries.Messaging;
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
        await InquiryEventWriter.CommitAsync(db, outbox, inquiry, InquirySubmittedMapper.Map(inquiry, configuration), cancellationToken);

        return Result.Success(inquiry.ToDto());
    }
}
