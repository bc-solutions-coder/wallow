using Wallow.Inquiries.Application.DTOs;

namespace Wallow.Inquiries.Application.Queries.GetSubmittedInquirySummaries;

public sealed record GetSubmittedInquirySummariesQuery(InquiryPageRequest Page, string SubmitterId);
