namespace Wallow.Identity.Domain.Entities;

/// <summary>An explicit management assignment independent of tenant and product privileges.</summary>
public sealed class PlatformOperator
{
    public Guid UserId { get; private set; }
    public DateTimeOffset AppointedAt { get; private set; }

    private PlatformOperator() { }

    public static PlatformOperator Appoint(WallowUser user, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(time);
        if (!user.IsActive || user.Id == Guid.Empty)
        {
            throw new InvalidOperationException("An operator needs an active account.");
        }

        return new PlatformOperator { UserId = user.Id, AppointedAt = time.GetUtcNow() };
    }
}
