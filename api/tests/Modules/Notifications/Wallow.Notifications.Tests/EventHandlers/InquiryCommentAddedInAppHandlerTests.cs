using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.InApp.Delivery;
using Wallow.Notifications.Application.EventHandlers;
using Wallow.Notifications.Domain.Enums;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Tests.EventHandlers;

public class InquiryCommentAddedInAppHandlerTests
{
    private readonly IInAppNotificationService _delivery = Substitute.For<IInAppNotificationService>();
    private readonly ILogger _logger = Substitute.For<ILogger>();

    [Fact]
    public async Task Handle_SendsInAppNotification_WhenNotInternal()
    {
        Guid submitterUserId = Guid.NewGuid();

        InquiryCommentAddedEvent @event = new()
        {
            InquiryCommentId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            AuthorId = Guid.NewGuid().ToString(),
            AuthorName = "Agent Smith",
            IsInternal = false,
            SubmitterUserId = submitterUserId,
            SubmitterEmail = "submitter@test.com",
            SubmitterName = "Test Submitter",
            InquirySubject = "Help needed",
            CommentContent = "We are looking into this."
        };

        await InquiryCommentAddedInAppHandler.Handle(@event, _delivery, _logger, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<InAppNotification>(request =>
                request.UserId == submitterUserId &&
                request.Type == NotificationType.InquiryComment &&
                request.ActionUrl == $"/dashboard/inquiries/{@event.InquiryId}" &&
                request.SourceModule == "Inquiries"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LongCommentPreservesEventIdentityAndEndsOnAValidCharacter()
    {
        string prefix = new('a', 998);
        InquiryCommentAddedEvent message = new()
        {
            InquiryCommentId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            AuthorId = "staff",
            AuthorName = "Staff",
            IsInternal = false,
            SubmitterUserId = Guid.NewGuid(),
            CommentContent = prefix + "📩 finished"
        };

        await InquiryCommentAddedInAppHandler.Handle(message, _delivery, _logger, TestContext.Current.CancellationToken);

        await _delivery.Received(1).SendAsync(
            Arg.Is<InAppNotification>(request => request.Message == prefix + "…" && request.SourceEventId == message.EventId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SkipsNotification_WhenIsInternal()
    {
        InquiryCommentAddedEvent @event = new()
        {
            InquiryCommentId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            AuthorId = Guid.NewGuid().ToString(),
            AuthorName = "Agent Smith",
            IsInternal = true,
            SubmitterUserId = Guid.NewGuid(),
            InquirySubject = "Help needed",
            CommentContent = "Internal note."
        };

        await InquiryCommentAddedInAppHandler.Handle(@event, _delivery, _logger, TestContext.Current.CancellationToken);

        await _delivery.DidNotReceive().SendAsync(
            Arg.Any<InAppNotification>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SkipsNotification_WhenSubmitterUserIdIsNull()
    {
        InquiryCommentAddedEvent @event = new()
        {
            InquiryCommentId = Guid.NewGuid(),
            InquiryId = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            AuthorId = Guid.NewGuid().ToString(),
            AuthorName = "Agent Smith",
            IsInternal = false,
            SubmitterUserId = null,
            InquirySubject = "Help needed",
            CommentContent = "We are looking into this."
        };

        await InquiryCommentAddedInAppHandler.Handle(@event, _delivery, _logger, TestContext.Current.CancellationToken);

        await _delivery.DidNotReceive().SendAsync(
            Arg.Any<InAppNotification>(),
            Arg.Any<CancellationToken>());
    }
}
