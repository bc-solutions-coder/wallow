using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Infrastructure.Persistence;

namespace Wallow.Inquiries.Application.Queries.GetInquirySummaries;

public sealed class GetInquirySummariesHandler(InquiriesDbContext db)
{
    public Task<InquiryWindow> Handle(GetInquirySummariesQuery query, CancellationToken ct) =>
        InquirySummaryProjection.ReadAsync(
            db.Inquiries,
            query.Page,
            ct);
}
