using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Channels.Push.Identity;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Domain.Channels.Push;

public sealed class DeviceRegistration : Entity<DeviceRegistrationId>, ITenantScoped
{
    public TenantId TenantId { get; init; }
    public UserId UserId { get; private set; }
    public PushPlatform Platform { get; private set; }
    public string Token { get; private set; } = null!;
    public WebPushSubscription? Subscription { get; private set; }
    public string? SigningKeyId { get; private set; }
    public Guid Generation { get; private set; } = Guid.NewGuid();
    public bool IsActive { get; private set; }
    public DateTimeOffset RegisteredAt { get; private set; }

    // ReSharper disable once UnusedMember.Local
    private DeviceRegistration() { } // EF Core

    private DeviceRegistration(
        UserId userId,
        TenantId tenantId,
        PushPlatform platform,
        string token,
        DateTimeOffset registeredAt)
        : base(DeviceRegistrationId.New())
    {
        UserId = userId;
        TenantId = tenantId;
        Platform = platform;
        // Apple identifies a byte string. Do not allow a case variant to acquire a second owner.
        Token = platform == PushPlatform.Apns && token.Length == 64 && token.All(char.IsAsciiHexDigit)
            ? token.ToLowerInvariant()
            : token;
        IsActive = true;
        RegisteredAt = registeredAt;
    }

    public static DeviceRegistration Register(
        UserId userId,
        TenantId tenantId,
        PushPlatform platform,
        string token,
        DateTimeOffset registeredAt)
    {
        return new DeviceRegistration(userId, tenantId, platform, token, registeredAt);
    }

    public static DeviceRegistration RegisterWebPush(UserId userId, TenantId tenantId,
        WebPushSubscription subscription, string signingKeyId, DateTimeOffset registeredAt)
    {
        DeviceRegistration registration = new(userId, tenantId, PushPlatform.WebPush, subscription.Endpoint, registeredAt)
        {
            Subscription = subscription,
            SigningKeyId = signingKeyId,
        };
        return registration;
    }

    public void Deactivate()
    {
        IsActive = false;
    }
}
