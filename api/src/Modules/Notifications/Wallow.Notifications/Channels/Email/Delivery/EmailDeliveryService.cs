using FluentValidation;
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
    IEmailService emailService,
    ITenantContext tenantContext,
    TimeProvider timeProvider,
    INotificationPreferenceChecker preferenceChecker) : IEmailDeliveryService
{
    public async Task SendAsync(
        EmailDelivery request,
        CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(request, cancellationToken);

        if (tenantContext.IsManagement && request.UserId is null && request.NotificationType is null)
        {
            // Account verification and recovery have no product owner. Keep their
            // links out of tenant storage. Provider failures retry via Wolverine.
            await emailService.SendAsync(request.To, request.From, request.Subject, request.Body, cancellationToken);
            return;
        }

        if (!tenantContext.IsResolved || tenantContext.IsMaintenance || tenantContext.IsManagement)
        {
            throw new UnauthorizedAccessException("A notification requires a verified owner.");
        }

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
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            emailMessage.MarkAsFailed(ex.Message, timeProvider);
        }

        await emailMessageRepository.SaveChangesAsync(cancellationToken);
    }
}
