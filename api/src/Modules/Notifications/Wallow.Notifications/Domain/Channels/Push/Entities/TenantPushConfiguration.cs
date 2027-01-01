using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Channels.Push.Identity;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Domain.Channels.Push.Entities;

public sealed class TenantPushConfiguration : AggregateRoot<TenantPushConfigurationId>, ITenantScoped
{
    public TenantId TenantId { get; init; }
    public PushPlatform Platform { get; private set; }
    public string EncryptedCredentials { get; private set; } = null!;
    public string? Profile { get; private set; }
    public string? ProfileRevision { get; private set; }
    public string? ProfileFingerprint { get; private set; }
    public Guid RoutingVersion { get; private set; } = Guid.NewGuid();
    public bool IsEnabled { get; private set; }

    // ReSharper disable once UnusedMember.Local
    private TenantPushConfiguration() { } // EF Core

    private TenantPushConfiguration(
        TenantId tenantId,
        PushPlatform platform,
        string encryptedCredentials,
        TimeProvider timeProvider)
        : base(TenantPushConfigurationId.New())
    {
        TenantId = tenantId;
        Platform = platform;
        EncryptedCredentials = encryptedCredentials;
        IsEnabled = true;
        SetCreated(timeProvider.GetUtcNow());
    }

    public static TenantPushConfiguration Create(
        TenantId tenantId,
        PushPlatform platform,
        string encryptedCredentials,
        TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedCredentials);

        return new TenantPushConfiguration(tenantId, platform, encryptedCredentials, timeProvider);
    }

    public static TenantPushConfiguration CreateManaged(TenantId tenant, PushPlatform platform, PushProfile profile, TimeProvider clock)
    {
        TenantPushConfiguration configuration = new(tenant, platform, string.Empty, clock);
        configuration.SelectProfile(profile, clock);
        return configuration;
    }

    public void SelectProfile(PushProfile profile, TimeProvider clock)
    {
        if (Platform == PushPlatform.WebPush || profile.TenantId != TenantId || profile.Platform != Platform)
        {
            throw new InvalidOperationException("Push profile scope does not match.");
        }
        if (ProfileFingerprint == profile.Fingerprint)
        {
            return;
        }

        EncryptedCredentials = string.Empty;
        Profile = profile.Name;
        ProfileRevision = profile.Revision;
        ProfileFingerprint = profile.Fingerprint;
        RoutingVersion = Guid.NewGuid();
        SetUpdated(clock.GetUtcNow());
    }

    public void UpdateCredentials(string encryptedCredentials, TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedCredentials);

        Profile = null;
        ProfileRevision = null;
        ProfileFingerprint = null;
        if (Platform != PushPlatform.WebPush)
        {
            RoutingVersion = Guid.NewGuid();
        }
        EncryptedCredentials = encryptedCredentials;
        SetUpdated(timeProvider.GetUtcNow());
    }

    public void Enable(TimeProvider timeProvider)
    {
        if (IsEnabled) { return; }
        RoutingVersion = Guid.NewGuid();
        IsEnabled = true;
        SetUpdated(timeProvider.GetUtcNow());
    }

    public void Disable(TimeProvider timeProvider)
    {
        if (!IsEnabled) { return; }
        RoutingVersion = Guid.NewGuid();
        IsEnabled = false;
        SetUpdated(timeProvider.GetUtcNow());
    }
}

public sealed record PushProfile(TenantId TenantId, PushPlatform Platform, string Name, string Revision, string Fingerprint);
