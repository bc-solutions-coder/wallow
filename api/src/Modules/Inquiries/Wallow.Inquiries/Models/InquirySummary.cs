using Wallow.Inquiries.Domain.Enums;
using Wallow.Inquiries.Domain.Identity;

namespace Wallow.Inquiries.Application.DTOs;

public sealed record InquirySummary(Guid Id, string Name, string? Company, string Status, DateTime CreatedAt);

public sealed record InquiryPosition(DateTime CreatedAt, InquiryId Id);

public sealed record InquiryPageRequest(InquiryStatus? Status, int Limit, InquiryPosition? After);

public sealed record InquiryWindow(IReadOnlyList<InquirySummary> Items, bool HasMore);
