using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wolverine;

namespace Wallow.Notifications.Application.EventHandlers;

public static class InquirySubmittedNotificationHandler
{
    public static async Task Handle(
        InquirySubmittedEvent message,
        Envelope envelope,
        InquiryStatusAudience audience,
        IEmailDeliveryService delivery,
        CancellationToken cancellationToken)
    {
        if (!await audience.IsAuthorizedAsync(message, envelope, cancellationToken))
        {
            throw new InvalidOperationException("Unverified inquiry submission.");
        }

        EmailSubmission result = await delivery.EnqueueAsync(InquirySubmittedEmail.Create(message), cancellationToken);
        if (result.Status is not (SubmissionStatus.Recorded or SubmissionStatus.Duplicate or SubmissionStatus.Disabled))
        {
            throw new InvalidOperationException($"Inquiry submission email could not be queued ({result.Status}).");
        }
    }
}
