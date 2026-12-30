using System.Security.Cryptography;
using System.Text;
using FluentValidation;
using Wallow.Notifications.Application.Channels.InApp.Interfaces;
using Wallow.Notifications.Domain.Channels.InApp.Entities;
using Wallow.Notifications.Domain.Channels.InApp.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Application.Channels.InApp.Delivery;

public sealed class InAppNotificationService(
    IValidator<InAppNotification> validator,
    INotificationRepository notificationRepository,
    INotificationService notificationService,
    ITenantContext tenantContext,
    TimeProvider timeProvider) : IInAppNotificationService
{
    public async Task SendAsync(
        InAppNotification request,
        CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(request, cancellationToken);

        NotificationId? deliveryId = null;
        if (request.SourceEventId is { } eventId)
        {
            // Stable across retries and distinct per tenant, recipient and notification kind.
            string key = FormattableString.Invariant($"{tenantContext.TenantId.Value:N}/{eventId:N}/{request.UserId:N}/{(int)request.Type}");
            deliveryId = NotificationId.Create(new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16)));
        }

        Notification notification = Notification.Create(
            tenantContext.TenantId,
            request.UserId,
            request.Type,
            request.Title,
            request.Message,
            timeProvider,
            actionUrl: request.ActionUrl,
            sourceModule: request.SourceModule,
            id: deliveryId);

        if (deliveryId.HasValue)
        {
            if (!await notificationRepository.TryInsertAsync(notification, cancellationToken))
            {
                return;
            }
        }
        else
        {
            notificationRepository.Add(notification);
            await notificationRepository.SaveChangesAsync(cancellationToken);
        }

        await notificationService.SendToUserAsync(
            request.UserId,
            request.Title,
            request.Message,
            request.Type.ToString(),
            request.ActionUrl,
            cancellationToken);
    }
}
