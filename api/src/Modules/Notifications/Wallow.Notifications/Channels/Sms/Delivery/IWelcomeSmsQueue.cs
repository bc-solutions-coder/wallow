using Wallow.Shared.Contracts.Identity.Events;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Application.Channels.Sms.Delivery;

public interface IWelcomeSmsQueue
{
    Task ReceiveAsync(UserRegisteredEvent registration, Guid? envelopeTenant, CancellationToken cancellationToken);
}

/// <summary>
/// A trusted source must independently attest to this registration, tenant, recipient,
/// current phone ownership and explicit consent at registration. Rotate the generation
/// on replacement or revocation. Wallow has no such production source today.
/// </summary>
public interface IWelcomeSmsVerifier
{
    Task<Guid?> VerifyAsync(TenantId tenant, Guid eventId, DateTime occurredAt, Guid userId, string phone, CancellationToken cancellationToken);
}
