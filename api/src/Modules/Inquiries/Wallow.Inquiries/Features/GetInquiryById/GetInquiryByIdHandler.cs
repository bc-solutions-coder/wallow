using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Application.Mappings;
using Wallow.Inquiries.Domain.Errors;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Results;

namespace Wallow.Inquiries.Application.Queries.GetInquiryById;

public sealed class GetInquiryByIdHandler(InquiriesDbContext db)
{
    public async Task<Result<InquiryDto>> Handle(
        GetInquiryByIdQuery query,
        CancellationToken cancellationToken)
    {
        InquiryId id = InquiryId.Create(query.InquiryId);
        InquiryDto? inquiry = await db.Inquiries.AsNoTracking()
            .Where(row => row.Id == id)
            .Select(InquiryMappings.Projection)
            .SingleOrDefaultAsync(cancellationToken);

        return inquiry is null
            ? Result.Failure<InquiryDto>(InquiriesErrors.InquiryNotFound)
            : Result.Success(inquiry);
    }
}
