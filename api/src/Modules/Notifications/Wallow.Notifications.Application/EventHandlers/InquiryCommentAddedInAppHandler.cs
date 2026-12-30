using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.InApp.Delivery;
using Wallow.Notifications.Domain.Enums;
using Wallow.Shared.Contracts.Inquiries.Events;

namespace Wallow.Notifications.Application.EventHandlers;

public static partial class InquiryCommentAddedInAppHandler
{
    public static async Task Handle(
        InquiryCommentAddedEvent message,
        IInAppNotificationService delivery,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        if (message.IsInternal)
        {
            LogSkippedInternal(logger, message.InquiryId, message.InquiryCommentId);
            return;
        }

        if (message.SubmitterUserId == null)
        {
            LogSkippedNoUser(logger, message.InquiryId, message.InquiryCommentId);
            return;
        }

        InAppNotification request = new(
            UserId: message.SubmitterUserId.Value,
            Type: NotificationType.InquiryComment,
            Title: $"New comment on your inquiry: {message.InquirySubject}",
            Message: message.CommentContent.Length <= 1000 ? message.CommentContent : message.CommentContent[..999] + "…",
            ActionUrl: $"/dashboard/inquiries/{message.InquiryId}",
            SourceModule: "Inquiries",
            SourceEventId: message.EventId);

        LogSendingNotification(logger, message.InquiryId, message.SubmitterUserId.Value, request.ActionUrl!);

        await delivery.SendAsync(request, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipping inquiry comment notification: comment {CommentId} on inquiry {InquiryId} is internal")]
    private static partial void LogSkippedInternal(ILogger logger, Guid inquiryId, Guid commentId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipping inquiry comment notification: comment {CommentId} on inquiry {InquiryId} has no submitter user ID")]
    private static partial void LogSkippedNoUser(ILogger logger, Guid inquiryId, Guid commentId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sending inquiry comment in-app notification for inquiry {InquiryId} to user {UserId}, actionUrl={ActionUrl}")]
    private static partial void LogSendingNotification(ILogger logger, Guid inquiryId, Guid userId, string actionUrl);
}
