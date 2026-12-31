using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Contracts.Realtime;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.Transports.Local;

namespace Wallow.Notifications.Application.EventHandlers;

public sealed class InquiryStatusChangedSseHandler : IConfigureLocalQueue
{
    public static void Configure(LocalQueueConfiguration configuration) => configuration.UseDurableInbox();

    public static async Task Handle(
        InquiryStatusChangedEvent message,
        Envelope envelope,
        InquiryStatusAudience audience,
        ISseDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        if (!await audience.IsAuthorizedAsync(message, envelope, cancellationToken))
        {
            return;
        }

        RealtimeEnvelope update = RealtimeEnvelope.Create(
            "Inquiries",
            "InquiryStatusUpdated",
            new { message.InquiryId, message.NewStatus }) with
        {
            RequiredPermission = PermissionType.InquiriesRead
        };

        await dispatcher.SendToTenantAsync(message.TenantId, update, cancellationToken);
    }
}
