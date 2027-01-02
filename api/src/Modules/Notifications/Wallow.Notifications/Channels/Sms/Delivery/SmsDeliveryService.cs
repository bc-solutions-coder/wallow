using FluentValidation;
using Wallow.Notifications.Application.Channels.Sms.Interfaces;
using Wallow.Notifications.Application.Preferences.Interfaces;
using Wallow.Notifications.Domain.Channels.Sms.Entities;
using Wallow.Notifications.Domain.Channels.Sms.ValueObjects;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Application.Channels.Sms.Delivery;

public sealed class SmsDeliveryService(
    IValidator<SmsDelivery> validator,
    ISmsMessageRepository smsMessageRepository,
    ISmsProvider smsProvider,
    ITenantContext tenantContext,
    TimeProvider timeProvider,
    INotificationPreferenceChecker preferenceChecker) : ISmsDeliveryService
{
    public async Task SendAsync(
        SmsDelivery request,
        CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(request, cancellationToken);

        if (tenantContext.IsManagement && request.UserId is null && request.NotificationType is null)
        {
            SmsDeliveryResult sent = await smsProvider.SendAsync(request.To, request.Body, cancellationToken);
            if (!sent.Success)
            {
                throw new InvalidOperationException("Account SMS could not be delivered.");
            }

            return;
        }

        if (request.UserId is not null && request.NotificationType is not null)
        {
            bool isEnabled = await preferenceChecker.IsChannelEnabledAsync(
                request.UserId.Value, ChannelType.Sms, request.NotificationType, cancellationToken);

            if (!isEnabled)
            {
                return;
            }
        }

        PhoneNumber to = PhoneNumber.Create(request.To);
        PhoneNumber? from = request.From is not null ? PhoneNumber.Create(request.From) : null;

        SmsMessage smsMessage = SmsMessage.Create(tenantContext.TenantId, to, from, request.Body, timeProvider);
        smsMessageRepository.Add(smsMessage);
        await smsMessageRepository.SaveChangesAsync(cancellationToken);

        try
        {
            SmsDeliveryResult deliveryResult = await smsProvider.SendAsync(
                request.To,
                request.Body,
                cancellationToken);

            if (deliveryResult.Success)
            {
                smsMessage.MarkAsSent(timeProvider);
            }
            else
            {
                smsMessage.MarkAsFailed(deliveryResult.ErrorMessage ?? "Unknown error", timeProvider);
            }
        }
        catch (Exception ex)
        {
            smsMessage.MarkAsFailed(ex.Message, timeProvider);
        }

        await smsMessageRepository.SaveChangesAsync(cancellationToken);
    }
}
