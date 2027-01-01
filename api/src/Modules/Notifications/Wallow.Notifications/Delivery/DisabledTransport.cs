using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Application.Channels.Sms.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;

namespace Wallow.Notifications.Infrastructure.Delivery;

public sealed class DisabledTransport : IEmailProvider, IPushProviderFactory, IPushProvider, ISmsProvider
{
    private const string Reason = "Notification transport disabled.";

    public Task<EmailDeliveryResult> SendAsync(EmailDeliveryRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new EmailDeliveryResult(false, Reason));

    public Task<SmsDeliveryResult> SendAsync(string to, string body, CancellationToken cancellationToken = default) =>
        Task.FromResult(new SmsDeliveryResult(false, null, Reason, Suppressed: true));

    public Task<IPushProvider> GetProviderAsync(DeviceRegistration device) => Task.FromResult<IPushProvider>(this);

    public Task<PushDeliveryResult> SendAsync(PushMessage message, string deviceToken, CancellationToken cancellationToken = default) =>
        Task.FromResult(new PushDeliveryResult(false, Reason, Suppressed: true));
}
