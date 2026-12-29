using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class InquiryStatusChangedNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();

    [Fact]
    public async Task Handle_SendsStatusChangeEmailToSubmitter()
    {
        Guid inquiryId = Guid.NewGuid();

        InquiryStatusChangedEvent @event = new()
        {
            InquiryId = inquiryId,
            OldStatus = "Open",
            NewStatus = "InProgress",
            ChangedAt = DateTime.UtcNow,
            SubmitterEmail = "submitter@test.com"
        };

        await InquiryStatusChangedNotificationHandler.Handle(@event, _delivery, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request =>
                request.To == "submitter@test.com" &&
                request.Subject.Contains(inquiryId.ToString()) &&
                request.Body.Contains("Open") &&
                request.Body.Contains("InProgress")),
            Arg.Any<CancellationToken>());
    }
}
