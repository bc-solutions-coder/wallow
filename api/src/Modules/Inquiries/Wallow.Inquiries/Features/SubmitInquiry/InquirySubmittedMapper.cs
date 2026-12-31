using Microsoft.Extensions.Configuration;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Events;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Inquiries.Application.Commands.SubmitInquiry;

internal static class InquirySubmittedMapper
{
    public static InquirySubmittedEvent Map(Inquiry inquiry, IConfiguration configuration)
    {
        InquirySubmittedDomainEvent fact = (InquirySubmittedDomainEvent)inquiry.DomainEvents.Single();
        return new InquirySubmittedEvent
        {
            EventId = fact.EventId,
            OccurredAt = fact.OccurredAt,
            InquiryId = fact.InquiryId,
            Name = fact.Name,
            Email = fact.Email,
            Company = fact.Company,
            Phone = fact.Phone,
            ProjectType = fact.ProjectType,
            Message = fact.Message,
            SubmittedAt = inquiry.CreatedAt,
            AdminEmail = configuration["Inquiries:AdminEmail"] ?? "admin@wallow.local",
            AdminUserIds = configuration.GetSection("Inquiries:AdminUserIds").Get<List<Guid>>() ?? []
        };
    }
}
