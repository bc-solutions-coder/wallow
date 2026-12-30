using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.EventHandlers;

public class InquiryCommentAddedNotificationHandlerTests
{
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly IEmailDeliveryService _delivery = Substitute.For<IEmailDeliveryService>();
    private readonly IEmailTemplateService _templateService = Substitute.For<IEmailTemplateService>();

    public InquiryCommentAddedNotificationHandlerTests()
    {
        _tenant.IsResolved.Returns(true);
        _tenant.TenantId.Returns(TenantId.New());
        _templateService.RenderAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => Task.FromResult("<html>rendered</html>"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MismatchedOrUnresolvedTenantCannotSendReply(bool resolved)
    {
        _tenant.IsResolved.Returns(resolved);
        InquiryCommentAddedEvent message = new()
        {
            InquiryCommentId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            TenantId = resolved ? Guid.NewGuid() : _tenant.TenantId.Value,
            AuthorId = "staff",
            AuthorName = "Support",
            IsInternal = false,
            SubmitterUserId = Guid.NewGuid(),
            SubmitterEmail = "owner@example.com"
        };

        await InquiryCommentAddedNotificationHandler.Handle(message, _tenant, _templateService, _delivery, TestContext.Current.CancellationToken);

        _delivery.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_SendsEmailToSubmitter_WhenNotInternal(bool linked)
    {
        InquiryCommentAddedEvent @event = new()
        {
            InquiryCommentId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            TenantId = _tenant.TenantId.Value,
            AuthorId = Guid.NewGuid().ToString(),
            AuthorName = "Support Agent",
            IsInternal = false,
            SubmitterUserId = linked ? Guid.NewGuid() : null,
            SubmitterEmail = "submitter@test.com",
            SubmitterName = "Jane Doe",
            InquirySubject = "Billing Question",
            CommentContent = "We have resolved your issue."
        };

        await InquiryCommentAddedNotificationHandler.Handle(@event, _tenant, _templateService, _delivery, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<EmailDelivery>(request =>
                request.To == "submitter@test.com" &&
                request.UserId == (linked ? UserId.Create(@event.SubmitterUserId!.Value) : null) &&
                request.NotificationType == "InquiryComment" &&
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
            TenantId = _tenant.TenantId.Value,
            AuthorId = Guid.NewGuid().ToString(),
            AuthorName = "Internal Agent",
            IsInternal = true,
            SubmitterEmail = "submitter@test.com",
            SubmitterName = "Jane Doe",
            InquirySubject = "Internal Note",
            CommentContent = "This is an internal note."
        };

        await InquiryCommentAddedNotificationHandler.Handle(@event, _tenant, _templateService, _delivery, TestContext.Current.CancellationToken);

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
            TenantId = _tenant.TenantId.Value,
            AuthorId = Guid.NewGuid().ToString(),
            AuthorName = "Alice Smith",
            IsInternal = false,
            SubmitterEmail = "bob@test.com",
            SubmitterName = "Bob",
            InquirySubject = "Feature Request",
            CommentContent = "Thank you for your feedback."
        };

        await InquiryCommentAddedNotificationHandler.Handle(@event, _tenant, _templateService, _delivery, TestContext.Current.CancellationToken);

        await _templateService.Received(1).RenderAsync(
            "inquirycomment",
            Arg.Any<object>(),
            Arg.Any<CancellationToken>());
    }
}
