using Wallow.Inquiries.Application.DTOs;

namespace Wallow.Inquiries.Api.Contracts;

public sealed record InquirySummaryPage(IReadOnlyList<InquirySummary> Items, string? NextCursor);
