using JetBrains.Annotations;

namespace Wallow.Notifications.Application.Channels.Sms.Interfaces;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public readonly record struct SmsDeliveryResult(bool Success, string? MessageSid, string? ErrorMessage, bool Suppressed = false);

public interface ISmsProvider
{
    Task<SmsDeliveryResult> SendAsync(string to, string body, CancellationToken cancellationToken = default);
}
