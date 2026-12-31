using System.Linq.Expressions;
using Wallow.Inquiries.Application.DTOs;
using Wallow.Inquiries.Domain.Entities;

namespace Wallow.Inquiries.Application.Mappings;

public static class InquiryMappings
{
    public static Expression<Func<Inquiry, InquiryDto>> Projection { get; } = inquiry =>
        new InquiryDto(
            inquiry.Id.Value,
            inquiry.Name,
            inquiry.Email,
            inquiry.Phone,
            inquiry.Company,
            inquiry.SubmitterId,
            inquiry.ProjectType,
            inquiry.BudgetRange,
            inquiry.Timeline,
            inquiry.Message,
            inquiry.Status.ToString(),
            inquiry.SubmitterIpAddress,
            inquiry.CreatedAt,
            inquiry.UpdatedAt);

    private static readonly Func<Inquiry, InquiryDto> _map = Projection.Compile();

    public static InquiryDto ToDto(this Inquiry inquiry) => _map(inquiry);

    public static InquiryCommentDto ToCommentDto(this InquiryComment comment)
    {
        return new InquiryCommentDto(
            Id: comment.Id.Value,
            InquiryId: comment.InquiryId.Value,
            AuthorId: comment.AuthorId,
            AuthorName: comment.AuthorName,
            Content: comment.Content,
            IsInternal: comment.IsInternal,
            CreatedAt: comment.CreatedAt);
    }
}
