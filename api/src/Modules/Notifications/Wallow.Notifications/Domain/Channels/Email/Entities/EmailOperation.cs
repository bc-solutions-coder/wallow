using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Domain.Channels.Email.Entities;

/// <summary>
/// Email is the channel discriminator. This receipt survives deletion of every message,
/// including a submission that had no eligible destinations in the first place.
/// </summary>
public sealed class EmailOperation : ITenantScoped
{
    public Guid Id { get; private init; }
    public TenantId TenantId { get; init; }
    public Guid SourceId { get; private init; }
    public string Purpose { get; private init; } = null!;
    public DateTimeOffset OccurredAt { get; private init; }

    private EmailOperation() { }

    public EmailOperation(TenantId tenantId, Guid sourceId, string purpose, DateTimeOffset occurredAt)
    {
        Id = Guid.NewGuid();
        TenantId = tenantId;
        SourceId = sourceId;
        Purpose = purpose;
        OccurredAt = occurredAt.ToUniversalTime();
    }
}
