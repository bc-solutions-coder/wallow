using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Events;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Inquiries.Application.Commands.SubmitInquiry;

internal static class InquirySubmittedMapper
{
    // Bind the configured audience to this submission without retaining an extra copy of the mailbox.
    public static string AudienceHash(InquirySubmittedEvent message) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            message.EventId,
            message.AdminEmail,
            message.AdminUserIds
        })));

    public static InquirySubmittedEvent Map(Inquiry inquiry, IConfiguration configuration)
    {
        InquirySubmittedDomainEvent fact = (InquirySubmittedDomainEvent)inquiry.DomainEvents.Single();
        return FromSubmission(inquiry, configuration, fact.EventId, fact.OccurredAt);
    }

    public static InquirySubmittedEvent FromSubmission(Inquiry inquiry, IConfiguration configuration, Guid id, DateTime occurredAt)
    {
        return new InquirySubmittedEvent
        {
            EventId = id,
            OccurredAt = occurredAt,
            TenantId = inquiry.TenantId.Value,
            InquiryId = inquiry.Id.Value,
            Name = inquiry.Name,
            Email = inquiry.Email,
            Company = inquiry.Company,
            Phone = inquiry.Phone,
            ProjectType = inquiry.ProjectType,
            Message = inquiry.Message,
            SubmittedAt = inquiry.CreatedAt,
            AdminEmail = configuration["Inquiries:AdminEmail"] ?? string.Empty,
            AdminUserIds = configuration.GetSection("Inquiries:AdminUserIds").Get<List<Guid>>() ?? []
        };
    }
}
