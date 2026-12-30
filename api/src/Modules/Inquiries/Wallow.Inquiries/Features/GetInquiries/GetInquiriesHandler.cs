using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Mappings;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Inquiries.Application.Queries.GetInquiries;

public sealed class GetInquiriesHandler(InquiriesDbContext db)
{
    public async Task<Result<IReadOnlyList<InquiryDto>>> Handle(
        GetInquiriesQuery query,
        CancellationToken cancellationToken)
    {
        IQueryable<Inquiry> rows = db.Inquiries.AsNoTracking();
        if (query.Status is { } status)
        {
            rows = rows.Where(row => row.Status == status);
        }

        List<InquiryDto> dtos = await rows
            .OrderByDescending(row => row.CreatedAt)
            .Select(InquiryMappings.Projection)
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<InquiryDto>>(dtos);
    }
}
