using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Infrastructure.Persistence;

namespace Wallow.Inquiries.Application.Queries.GetSubmittedInquirySummaries;

public sealed class GetSubmittedInquirySummariesHandler(InquiriesDbContext db)
{
    public Task<InquiryWindow> Handle(GetSubmittedInquirySummariesQuery query, CancellationToken ct) =>
        InquirySummaryProjection.ReadAsync(
            db.Inquiries.Where(row => row.SubmitterId == query.SubmitterId),
            query.Page,
            ct);
}
