using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Infrastructure.Delivery;

/// <summary>Only operator-provisioned, unambiguous revisions can be selected by an administrator.</summary>
public sealed class PushProfileCatalog(IOptionsMonitor<ManagedPushOptions> options, IHostEnvironment environment)
    : IPushProfileCatalog
{
    public bool IsValidAppleCredential(string credentials) => ApnsPushProvider.IsValidConfiguration(credentials);

    public PushProfile? Resolve(TenantId tenant, PushPlatform platform, string name, string revision) =>
        Find(tenant, platform, name, revision) is { } route
            ? new(tenant, platform, name, revision, route.Fingerprint())
            : null;

    public bool IsCurrent(TenantPushConfiguration configuration) => Current(configuration) is not null;

    internal PushRoute? Current(TenantPushConfiguration config) =>
        config.EncryptedCredentials.Length == 0 && config.Profile is { } name && config.ProfileRevision is { } revision &&
        Find(config.TenantId, config.Platform, name, revision) is { } route && route.Fingerprint() == config.ProfileFingerprint
            ? route
            : null;

    internal bool IsDisabled(TenantPushConfiguration config) =>
        options.CurrentValue.Routes.Any(r => !r.Enabled && r.TenantId == config.TenantId.Value &&
            r.Platform == config.Platform && r.Profile == config.Profile && r.Revision == config.ProfileRevision &&
            r.Fingerprint() == config.ProfileFingerprint);

    private PushRoute? Find(TenantId tenant, PushPlatform platform, string name, string revision)
    {
        PushRoute[] matches = options.CurrentValue.Routes.Where(r => r.TenantId == tenant.Value &&
            r.Platform == platform && r.Profile == name && r.Revision == revision).Take(2).ToArray();
        return matches is [{ Enabled: true } route] && route.IsValidEndpoint(environment) && ApprisePushAdapter.IsValidProfile(route)
            ? route
            : null;
    }
}
