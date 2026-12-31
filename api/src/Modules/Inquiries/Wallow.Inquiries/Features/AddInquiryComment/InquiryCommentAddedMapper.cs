using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Events;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Inquiries.Application.Commands.AddInquiryComment;

internal static class InquiryCommentAddedMapper
{
    public static InquiryCommentAddedEvent Map(InquiryComment comment, Inquiry parent)
    {
        InquiryCommentAddedDomainEvent fact = (InquiryCommentAddedDomainEvent)comment.DomainEvents.Single();
        return new InquiryCommentAddedEvent
        {
            EventId = fact.EventId,
            OccurredAt = fact.OccurredAt,
            InquiryCommentId = fact.InquiryCommentId,
            InquiryId = fact.InquiryId,
            TenantId = fact.TenantId,
            AuthorId = fact.AuthorId,
            AuthorName = comment.AuthorName,
            IsInternal = fact.IsInternal,
            SubmitterEmail = parent.Email,
            SubmitterName = parent.Name,
            SubmitterUserId = Guid.TryParse(parent.SubmitterId, out Guid userId) ? userId : null,
            InquirySubject = parent.ProjectType,
            CommentContent = fact.CommentContent
        };
    }
}
