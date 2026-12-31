using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Events;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Inquiries.Application.Commands.AddInquiryComment;

internal static class InquiryCommentAddedMapper
{
    public static InquiryCommentAddedEvent Map(InquiryComment comment, Inquiry parent)
    {
        InquiryCommentAddedDomainEvent fact = (InquiryCommentAddedDomainEvent)comment.DomainEvents.Single();
        return FromComment(comment, parent, fact.EventId, fact.OccurredAt,
            Guid.TryParse(parent.SubmitterId, out Guid userId) ? userId : null);
    }

    public static InquiryCommentAddedEvent FromComment(InquiryComment comment, Inquiry parent, Guid id, DateTime occurredAt, Guid? submitter)
    {
        return new InquiryCommentAddedEvent
        {
            EventId = id,
            OccurredAt = occurredAt,
            InquiryCommentId = comment.Id.Value,
            InquiryId = comment.InquiryId.Value,
            TenantId = comment.TenantId.Value,
            AuthorId = comment.AuthorId,
            AuthorName = comment.AuthorName,
            IsInternal = comment.IsInternal,
            SubmitterEmail = parent.Email,
            SubmitterName = parent.Name,
            SubmitterUserId = submitter,
            InquirySubject = parent.ProjectType,
            CommentContent = comment.Content
        };
    }
}
