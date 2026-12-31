using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wolverine;

namespace Wallow.Notifications.Application.EventHandlers;

public static class InquiryCommentAddedNotificationHandler
{
    public static async Task Handle(
        InquiryCommentAddedEvent message,
        Envelope envelope,
        InquiryStatusAudience audience,
        IEmailDeliveryService delivery,
        CancellationToken cancellationToken)
    {
        if (message.IsInternal)
        {
            return;
        }
        if (!await audience.IsAuthorizedAsync(message, envelope, cancellationToken))
        {
            throw new InvalidOperationException("Unverified inquiry comment.");
        }

        EmailSubmission result = await delivery.EnqueueAsync(InquiryCommentEmail.Create(message), cancellationToken);
        if (result.Status is not (SubmissionStatus.Recorded or SubmissionStatus.Duplicate or SubmissionStatus.Disabled))
        {
            throw new InvalidOperationException($"Inquiry comment email could not be queued ({result.Status}).");
        }
    }
}
