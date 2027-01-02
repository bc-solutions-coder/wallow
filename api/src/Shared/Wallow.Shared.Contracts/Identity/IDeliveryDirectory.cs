namespace Wallow.Shared.Contracts.Identity;

/// <summary>Live delivery eligibility inside the currently verified owner.</summary>
public interface IDeliveryDirectory
{
    Task<DeliveryRecipient?> FindAsync(Guid userId, string? applicationClientId, CancellationToken cancellationToken);
    Task<IReadOnlyList<DeliveryRecipient>> ReviewersAsync(CancellationToken cancellationToken);
}

public sealed record DeliveryRecipient(Guid UserId, string? ConfirmedEmail);
