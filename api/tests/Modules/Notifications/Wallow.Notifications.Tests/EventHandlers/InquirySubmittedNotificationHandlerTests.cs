using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class InquirySubmittedNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();

    [Fact]
    public async Task Handle_SendsEmailToAdmin()
    {
        InquirySubmittedEvent @event = new()
        {
            InquiryId = Guid.NewGuid(),
            Name = "Jane Doe",
            Email = "jane@test.com",
            Phone = "555-0100",
            ProjectType = "Sales Question",
            Message = "I have a question about pricing.",
            SubmittedAt = DateTime.UtcNow,
            AdminEmail = "admin@company.com",
            AdminUserIds = []
        };

        await InquirySubmittedNotificationHandler.Handle(@event, _delivery, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request =>
                request.To == "admin@company.com" &&
                request.Subject.Contains("Sales Question") &&
                request.Body.Contains("Jane Doe")),
            Arg.Any<CancellationToken>());
    }
}
