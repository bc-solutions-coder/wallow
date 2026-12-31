using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Errors;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Inquiries.Messaging;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Results;
using Wolverine.Attributes;
using Wolverine.EntityFrameworkCore;

namespace Wallow.Inquiries.Application.Commands.AddInquiryComment;

[NonTransactional]
public static class AddInquiryCommentHandler
{
    public static async Task<Result<InquiryCommentId>> HandleAsync(
        AddInquiryCommentCommand command,
        InquiriesDbContext db,
        IDbContextOutbox outbox,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        Inquiry? parent = await db.Inquiries.AsNoTracking().SingleOrDefaultAsync(row => row.Id == command.InquiryId, cancellationToken);
        if (parent is null)
        {
            return Result.Failure<InquiryCommentId>(InquiriesErrors.InquiryNotFound);
        }

        InquiryComment comment = InquiryComment.Create(
            parent.TenantId,
            parent.Id,
            command.AuthorId,
            command.AuthorName,
            command.Content,
            command.IsInternal,
            timeProvider);

        db.InquiryComments.Add(comment);
        InquiryCommentAddedEvent message = InquiryCommentAddedMapper.Map(comment, parent);
        db.Notices.Add(new InquiryNotice(message.EventId, parent.TenantId, parent.Id, message.OccurredAt, comment.Id, message.SubmitterUserId));
        await InquiryEventWriter.CommitAsync(db, outbox, comment, message, cancellationToken);

        return Result.Success(comment.Id);
    }
}
