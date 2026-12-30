using Microsoft.Extensions.Configuration;
using Wallow.Inquiries.Application.Commands.SubmitInquiry;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Inquiries.Tests.Features.SubmitInquiry;

public sealed class SubmitInquiryHandlerTests
{
    [Fact]
    public void SubmissionKeepsTheOriginalFactAndConfiguredRecipients()
    {
        Guid admin = Guid.NewGuid();
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Inquiries:AdminEmail"] = "admin@example.com",
            ["Inquiries:AdminUserIds:0"] = admin.ToString()
        }).Build();

        Inquiry inquiry = InquiryTestDatabase.NewInquiry();
        InquirySubmittedEvent message = InquirySubmittedMapper.Map(inquiry, config);
        message.AdminEmail.Should().Be("admin@example.com");
        message.AdminUserIds.Should().Equal(admin);
        message.InquiryId.Should().Be(inquiry.Id.Value);
        message.Email.Should().Be(inquiry.Email);
        message.SubmittedAt.Should().Be(inquiry.CreatedAt);
        message.EventId.Should().Be(inquiry.DomainEvents.Single().EventId);
        message.OccurredAt.Should().Be(inquiry.DomainEvents.Single().OccurredAt);
        InquirySubmittedMapper.Map(inquiry, config).EventId.Should().Be(message.EventId);
    }
}
