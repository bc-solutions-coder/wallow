using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wolverine;

namespace Wallow.Notifications.Application.EventHandlers;

public static class InquiryCommentAddedSseHandler
{
    public static async Task Handle(
        InquiryCommentAddedEvent message,
        Envelope source,
        InquiryStatusAudience audience,
        ISseDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        if (!await audience.IsAuthorizedAsync(message, source, cancellationToken))
        {
            return;
        }

        RealtimeEnvelope envelope = RealtimeEnvelope.Create(
            "Inquiries",
            "InquiryCommentAdded",
            message);

        if (message.IsInternal)
        {
            await dispatcher.SendToTenantPermissionAsync(message.TenantId, PermissionType.InquiriesRead, envelope, cancellationToken);
            return;
        }

        if (Guid.TryParse(message.AuthorId, out Guid author) && message.SubmitterUserId == author)
        {
            await dispatcher.SendToTenantPermissionAsync(message.TenantId, PermissionType.InquiriesRead, envelope, cancellationToken);
        }
        else if (message.SubmitterUserId.HasValue)
        {
            await dispatcher.SendToTenantAsync(message.TenantId,
                envelope with { TargetUserId = message.SubmitterUserId.Value.ToString() }, cancellationToken);
        }
    }
}
