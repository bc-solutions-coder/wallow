using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Events;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Inquiries.Application.Commands.UpdateInquiryStatus;

internal static class InquiryStatusChangedMapper
{
    public static InquiryStatusChangedEvent Map(Inquiry inquiry)
    {
        InquiryStatusChangedDomainEvent fact = (InquiryStatusChangedDomainEvent)inquiry.DomainEvents.Single();
        return new InquiryStatusChangedEvent
        {
            EventId = fact.EventId,
            TenantId = inquiry.TenantId.Value,
            SubmitterId = inquiry.SubmitterId,
            OccurredAt = inquiry.UpdatedAt ?? fact.OccurredAt,
            InquiryId = fact.InquiryId,
            OldStatus = fact.OldStatus,
            NewStatus = fact.NewStatus,
            ChangedAt = inquiry.UpdatedAt ?? fact.OccurredAt,
            SubmitterEmail = inquiry.Email
        };
    }
}
