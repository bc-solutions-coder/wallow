using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.Preferences.Interfaces;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.ValueObjects;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Shared.Contracts.Notifications.Email;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Application.Channels.Email.Delivery;

public sealed class EmailDeliveryService(
    IValidator<EmailDelivery> validator,
    IEmailMessageRepository emailMessageRepository,
    [FromKeyedServices("legacy-smtp")] IEmailService emailService,
    ITenantContext tenantContext,
    TimeProvider timeProvider,
    INotificationPreferenceChecker preferenceChecker,
    IManagedEmailQueue managedQueue) : IEmailDeliveryService
{
    public Task<EmailSubmission> EnqueueAsync(ManagedEmail request, CancellationToken cancellationToken) =>
        managedQueue.EnqueueAsync(request, cancellationToken);

    public async Task SendAsync(
        EmailDelivery request,
        CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(request, cancellationToken);

        if (request.UserId is not null && request.NotificationType is not null)
        {
            bool isEnabled = await preferenceChecker.IsChannelEnabledAsync(
                request.UserId.Value, ChannelType.Email, request.NotificationType, cancellationToken);

            if (!isEnabled)
            {
                return;
            }
        }

        EmailAddress to = EmailAddress.Create(request.To);
        EmailAddress? from = string.IsNullOrWhiteSpace(request.From)
            ? null
            : EmailAddress.Create(request.From);
        EmailContent content = EmailContent.Create(request.Subject, request.Body);

        EmailMessage emailMessage = EmailMessage.Create(tenantContext.TenantId, to, from, content, timeProvider);
        emailMessageRepository.Add(emailMessage);
        await emailMessageRepository.SaveChangesAsync(cancellationToken);

        try
        {
            await emailService.SendAsync(
                request.To,
                request.From,
                request.Subject,
                request.Body,
                cancellationToken);

            emailMessage.MarkAsSent(timeProvider);
        }
        catch (Exception)
        {
            emailMessage.MarkAsFailed("SMTP submission failed.", timeProvider);
        }

        await emailMessageRepository.SaveChangesAsync(cancellationToken);
    }
}
