using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class InquiryCommentAddedNotificationHandlerTests
{
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();
    private readonly IEmailTemplateService _templateService = Substitute.For<IEmailTemplateService>();

    public InquiryCommentAddedNotificationHandlerTests()
    {
        _templateService.RenderAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => Task.FromResult("<html>rendered</html>"));
    }

    [Fact]
    public async Task Handle_SendsEmailToSubmitter_WhenNotInternal()
    {
        InquiryCommentAddedEvent @event = new()
        {
            InquiryCommentId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            AuthorId = Guid.NewGuid().ToString(),
            AuthorName = "Support Agent",
            IsInternal = false,
            SubmitterEmail = "submitter@test.com",
            SubmitterName = "Jane Doe",
            InquirySubject = "Billing Question",
            CommentContent = "We have resolved your issue."
        };

        await InquiryCommentAddedNotificationHandler.Handle(@event, _templateService, _delivery, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request =>
                request.To == "submitter@test.com" &&
                request.Subject == "New Comment on Your Inquiry"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SkipsEmail_WhenIsInternal()
    {
        InquiryCommentAddedEvent @event = new()
        {
            InquiryCommentId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            AuthorId = Guid.NewGuid().ToString(),
            AuthorName = "Internal Agent",
            IsInternal = true,
            SubmitterEmail = "submitter@test.com",
            SubmitterName = "Jane Doe",
            InquirySubject = "Internal Note",
            CommentContent = "This is an internal note."
        };

        await InquiryCommentAddedNotificationHandler.Handle(@event, _templateService, _delivery, TestContext.Current.CancellationToken);

        await _delivery.DidNotReceive().SendAsync(
            Arg.Any<EmailDelivery>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_UsesInquiryCommentTemplate()
    {
        InquiryCommentAddedEvent @event = new()
        {
            InquiryCommentId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            AuthorId = Guid.NewGuid().ToString(),
            AuthorName = "Alice Smith",
            IsInternal = false,
            SubmitterEmail = "bob@test.com",
            SubmitterName = "Bob",
            InquirySubject = "Feature Request",
            CommentContent = "Thank you for your feedback."
        };

        await InquiryCommentAddedNotificationHandler.Handle(@event, _templateService, _delivery, TestContext.Current.CancellationToken);

        await _templateService.Received(1).RenderAsync(
            "inquirycomment",
            Arg.Any<object>(),
            Arg.Any<CancellationToken>());
    }
}
