using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Mappings;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Inquiries.Application.Queries.GetSubmittedInquiries;

public sealed class GetSubmittedInquiriesHandler(InquiriesDbContext db)
{
    public async Task<Result<IReadOnlyList<InquiryDto>>> Handle(
        GetSubmittedInquiriesQuery query,
        CancellationToken cancellationToken)
    {
        List<InquiryDto> dtos = await db.Inquiries.AsNoTracking()
            .Where(row => row.SubmitterId == query.SubmitterId)
            .OrderByDescending(row => row.CreatedAt)
            .Select(InquiryMappings.Projection)
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<InquiryDto>>(dtos);
    }
}
