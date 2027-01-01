using Microsoft.Extensions.Logging;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wolverine;

namespace Wallow.Notifications.Application.Channels.Push.Commands.DeliverPush;

public sealed partial class DeliverPushHandler(
    IPushProviderFactory pushProviderFactory,
    IPushMessageRepository pushMessageRepository,
    IDeviceRegistrationRepository deviceRegistrationRepository,
    TimeProvider timeProvider,
    ILogger<DeliverPushHandler> logger,
    IMessageBus messageBus)
{
    public async Task Handle(
        DeliverPushCommand command,
        CancellationToken cancellationToken)
    {
        PushMessage? pushMessage = await pushMessageRepository.GetByIdAsync(
            command.PushMessageId, cancellationToken);

        if (pushMessage is null || pushMessage.CreatedAt <= timeProvider.GetUtcNow().AddDays(-1).UtcDateTime)
        {
            LogPushMessageNotFound(logger, command.PushMessageId.Value);
            return;
        }

        DeviceRegistration? device = await deviceRegistrationRepository.GetByIdAsync(command.DeviceRegistrationId, cancellationToken);
        if (device is null || !device.IsActive || device.UserId != pushMessage.RecipientId ||
            device.Generation != command.Generation)
        {
            LogDeviceUnavailable(logger, command.DeviceRegistrationId.Value);
            return;
        }

        TimeSpan? retryDelay = null;
        try
        {
            IPushProvider provider = await pushProviderFactory.GetProviderAsync(device);

            PushDeliveryResult result = await provider.SendAsync(
                pushMessage, device.Token, cancellationToken);

            if (result.Uncertain)
            {
                pushMessage.MarkFailed("delivery-unknown", timeProvider);
                LogPushFailed(logger, command.PushMessageId.Value);
            }
            else if (result.Success)
            {
                pushMessage.MarkAccepted(timeProvider);
                LogPushDelivered(logger, command.PushMessageId.Value);
            }
            else if (result.Suppressed)
            {
                pushMessage.MarkFailed("provider-suppressed", timeProvider);
            }
            else
            {
                if (result.SubscriptionExpired)
                {
                    device.Deactivate();
                    await deviceRegistrationRepository.SaveDeactivationAsync(device, cancellationToken);
                }
                pushMessage.MarkFailed(result.SubscriptionExpired ? "subscription-expired" : "delivery-failed", timeProvider);
                if (result.Retryable && command.Attempt < 2)
                {
                    retryDelay = result.RetryAfter ?? TimeSpan.FromSeconds(30 * (command.Attempt + 1));
                }
                LogPushFailed(logger, command.PushMessageId.Value);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            pushMessage.MarkFailed("Push transport unavailable", timeProvider);
            LogPushException(logger, command.PushMessageId.Value);
#pragma warning disable MA0054 // Provider exceptions can echo device tokens and content.
            throw new InvalidOperationException("Push transport unavailable");
#pragma warning restore MA0054
        }
        finally
        {
            pushMessageRepository.Update(pushMessage);
            await pushMessageRepository.SaveChangesAsync(cancellationToken);
        }
        if (retryDelay is TimeSpan delay)
        {
            await messageBus.PublishAsync(command with { Attempt = command.Attempt + 1 }, new DeliveryOptions { ScheduleDelay = delay });
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Skipping push for unavailable device registration {DeviceRegistrationId}")]
    private static partial void LogDeviceUnavailable(ILogger logger, Guid deviceRegistrationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Push message {PushMessageId} not found")]
    private static partial void LogPushMessageNotFound(ILogger logger, Guid pushMessageId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Push message {PushMessageId} accepted by push provider")]
    private static partial void LogPushDelivered(ILogger logger, Guid pushMessageId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Push message {PushMessageId} delivery failed")]
    private static partial void LogPushFailed(ILogger logger, Guid pushMessageId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Push message {PushMessageId} delivery threw exception")]
    private static partial void LogPushException(ILogger logger, Guid pushMessageId);
}
