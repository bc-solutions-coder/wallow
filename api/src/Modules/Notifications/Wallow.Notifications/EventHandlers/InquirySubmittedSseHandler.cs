using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wolverine;

namespace Wallow.Notifications.Application.EventHandlers;

public static class InquirySubmittedSseHandler
{
    public static async Task Handle(
        InquirySubmittedEvent message,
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
            "InquirySubmitted",
            new { message.InquiryId, message.Name, message.Email }) with
        {
            RequiredPermission = PermissionType.InquiriesRead
        };

        await dispatcher.SendToTenantAsync(message.TenantId, envelope, cancellationToken);
    }
}
