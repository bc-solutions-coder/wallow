using System.Text.Json;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wolverine.Util;

namespace Wallow.Inquiries.Tests.Contracts;

public sealed class InquiryEventTests
{
    [Theory]
    [InlineData(typeof(InquirySubmittedEvent), "InquirySubmittedEvent", """
        {"name":"Test","email":"test@example.com","phone":"555-0100","projectType":"Web","message":"Question","submittedAt":"2026-01-01T00:00:00Z","adminEmail":"admin@example.com"}
        """)]
    [InlineData(typeof(InquiryStatusChangedEvent), "InquiryStatusChangedEvent", """
        {"oldStatus":"New","newStatus":"Reviewed","changedAt":"2026-01-01T00:00:00Z","submitterEmail":"test@example.com"}
        """)]
    [InlineData(typeof(InquiryCommentAddedEvent), "InquiryCommentAddedEvent", """
        {"inquiryCommentId":"cd917fcf-5da5-4568-a5ca-1a7988cd4002","tenantId":"89443721-727f-4440-a0ef-b8e2305f744b","authorId":"staff","authorName":"Staff","isInternal":false}
        """)]
    public void OriginalMessageNameAndPayloadRemainReadable(Type type, string name, string fields)
    {
        type.Assembly.GetName().Name.Should().Be("Wallow.Inquiries.Contracts");
        type.ToMessageTypeName().Should().Be("Wallow.Shared.Contracts.Inquiries.Events." + name);
        string payload = """
            {"inquiryId":"4b26c322-7dd6-421c-9dc9-75f229479a2b","eventId":"05426128-3745-4f5b-b500-1af4807d8ab0","occurredAt":"2026-01-01T00:00:00Z",
            """ + fields[1..];
        IntegrationEvent message = (IntegrationEvent)JsonSerializer.Deserialize(payload, type, JsonSerializerOptions.Web)!;
        JsonElement roundTrip = JsonSerializer.SerializeToElement(message, type, JsonSerializerOptions.Web);
        foreach (JsonProperty property in JsonSerializer.Deserialize<JsonElement>(payload).EnumerateObject())
        {
            JsonElement.DeepEquals(roundTrip.GetProperty(property.Name), property.Value).Should().BeTrue(property.Name);
        }
    }

    [Fact]
    public void InquirySubmittedEvent_WithAllProperties_HasCorrectValues()
    {
        Guid inquiryId = Guid.NewGuid();

        InquirySubmittedEvent evt = new()
        {
            InquiryId = inquiryId,
            Name = "Jane Doe",
            Email = "jane@example.com",
            Company = "Acme",
            Phone = "+1-555-0200",
            ProjectType = "Question",
            Message = "Hello, I have a question",
            SubmittedAt = DateTime.UtcNow,
            AdminEmail = "admin@wallow.dev",
            AdminUserIds = []
        };

        evt.InquiryId.Should().Be(inquiryId);
        evt.Name.Should().Be("Jane Doe");
        evt.Company.Should().Be("Acme");
        evt.Phone.Should().Be("+1-555-0200");
    }

    [Fact]
    public void InquirySubmittedEvent_OptionalFields_CanBeNull()
    {
        InquirySubmittedEvent evt = new()
        {
            InquiryId = Guid.NewGuid(),
            Name = "John",
            Email = "john@example.com",
            Phone = "+1-555-0100",
            ProjectType = "Subject",
            Message = "Message",
            SubmittedAt = DateTime.UtcNow,
            AdminEmail = "admin@wallow.dev",
            AdminUserIds = []
        };

        evt.Company.Should().BeNull();
    }

    [Fact]
    public void InquiryStatusChangedEvent_WithAllProperties_HasCorrectValues()
    {
        InquiryStatusChangedEvent evt = new()
        {
            InquiryId = Guid.NewGuid(),
            OldStatus = "Pending",
            NewStatus = "InProgress",
            ChangedAt = DateTime.UtcNow,
            SubmitterEmail = "user@example.com"
        };

        evt.OldStatus.Should().Be("Pending");
        evt.NewStatus.Should().Be("InProgress");
        evt.SubmitterEmail.Should().Be("user@example.com");
    }
}
