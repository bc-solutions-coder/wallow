using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.Transports.Local;

namespace Wallow.Notifications.Application.EventHandlers;

public sealed class InquiryStatusChangedNotificationHandler : IConfigureLocalQueue
{
    public static void Configure(LocalQueueConfiguration configuration) => configuration.UseDurableInbox();

    public static async Task Handle(
        InquiryStatusChangedEvent message,
        Envelope envelope,
        InquiryStatusAudience audience,
        IEmailDeliveryService delivery,
        CancellationToken cancellationToken)
    {
        if (!await audience.IsAuthorizedAsync(message, envelope, cancellationToken))
        {
            throw new InvalidOperationException("Unverified inquiry status transition.");
        }

        EmailSubmission result = await delivery.EnqueueAsync(InquiryStatusEmail.Create(message), cancellationToken);
        if (result.Status is not (SubmissionStatus.Recorded or SubmissionStatus.Duplicate or SubmissionStatus.Disabled))
        {
            // Preserve recoverable configuration failures for explicit replay. Never fall back to SMTP.
            throw new InvalidOperationException($"Inquiry status email could not be queued ({result.Status}).");
        }
    }
}
