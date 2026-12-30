using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Domain.Errors;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Inquiries.Application.Queries.GetInquiryComments;

public sealed class GetInquiryCommentsHandler(InquiriesDbContext db)
{
    public async Task<Result<IReadOnlyList<InquiryCommentDto>>> Handle(
        GetInquiryCommentsQuery query,
        CancellationToken cancellationToken)
    {
        // A staff reader may request an empty collection for a missing parent.
        // Other callers must prove ownership even when the collection is empty.
        if (!query.IncludeInternal && (query.SubmitterId is null ||
            !await db.Inquiries.AnyAsync(row => row.Id == query.InquiryId && row.SubmitterId == query.SubmitterId, cancellationToken)))
        {
            return Result.Failure<IReadOnlyList<InquiryCommentDto>>(InquiriesErrors.InquiryNotFound);
        }

        List<InquiryCommentDto> comments = await db.InquiryComments.AsNoTracking()
            .Where(row => row.InquiryId == query.InquiryId && (query.IncludeInternal || !row.IsInternal))
            .OrderBy(row => row.CreatedAt)
            .Select(row => new InquiryCommentDto(row.Id.Value, row.InquiryId.Value,
                row.AuthorId, row.AuthorName, row.Content, row.IsInternal, row.CreatedAt))
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<InquiryCommentDto>>(comments);
    }
}
