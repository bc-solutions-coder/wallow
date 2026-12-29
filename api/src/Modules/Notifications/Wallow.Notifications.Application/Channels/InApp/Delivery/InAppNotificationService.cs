using FluentValidation;
using Wallow.Notifications.Application.Channels.InApp.Interfaces;
using Wallow.Notifications.Domain.Channels.InApp.Entities;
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

        Notification notification = Notification.Create(
            tenantContext.TenantId,
            request.UserId,
            request.Type,
            request.Title,
            request.Message,
            timeProvider,
            actionUrl: request.ActionUrl,
            sourceModule: request.SourceModule);

        notificationRepository.Add(notification);
        await notificationRepository.SaveChangesAsync(cancellationToken);

        await notificationService.SendToUserAsync(
            request.UserId,
            request.Title,
            request.Message,
            request.Type.ToString(),
            request.ActionUrl,
            cancellationToken);
    }
}
