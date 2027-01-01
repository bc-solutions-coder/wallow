using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Infrastructure.Delivery;

public sealed class ManagedEmailOptions
{
    public bool SharedEnabled { get; set; }
    public bool IdentityEnabled { get; set; }
    public Collection<EmailRoute> RetiringRoutes { get; set; } = [];
    public Collection<EmailRoute> PlatformRoutes { get; set; } = [];
    public bool EnqueueEnabled { get; set; }
    public bool DispatchEnabled { get; set; }
    public Collection<EmailRoute> Routes { get; set; } = [];
}

public sealed class EmailRoute : AppriseRoute
{
    public string Purpose { get; set; } = "";
    public string SenderProfile { get; set; } = "";
    public EmailPolicy Policy { get; set; }
    public string? NotificationType { get; set; }

    // Pin the actual route as well as the operator's revision. Credentials may rotate.
    public string Fingerprint() => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
    {
        TenantId,
        Purpose,
        SenderProfile,
        Policy,
        NotificationType,
        Revision,
        Origin,
        ConfigurationKey,
        Tag,
        Username,
        RejectsBeforeSendOn429
    })));
}

public sealed partial class EmailRoutes(IOptionsMonitor<ManagedEmailOptions> options, IHostEnvironment environment)
{
    public EmailRoute? Resolve(TenantId tenant, string purpose, string profile, EmailPolicy policy, string? type, string? pinned = null)
    {
        EmailRoute[] matches = Candidates(options.CurrentValue.Routes, pinned).Where(r => r.TenantId == tenant.Value &&
            r.Purpose == purpose && r.SenderProfile == profile && r.Policy == policy && r.NotificationType == type).Take(2).ToArray();
        if (matches.Length != 1 || tenant == default || tenant == TenantId.Platform)
        {
            return null;
        }

        EmailRoute route = matches[0];
        return IsValid(route) ? route : null;
    }

    internal EmailRoute? ResolvePlatform(string purpose, string? pinned = null)
    {
        EmailRoute[] matches = Candidates(options.CurrentValue.PlatformRoutes, pinned).Where(r => r.Purpose == purpose &&
            r.TenantId == Guid.Empty && r.SenderProfile == "identity" && r.Policy == EmailPolicy.Required &&
            r.NotificationType is null).Take(2).ToArray();
        return matches.Length == 1 && IsValid(matches[0]) ? matches[0] : null;
    }

    private IEnumerable<EmailRoute> Candidates(Collection<EmailRoute> current, string? pinned) =>
        pinned is null ? current : current.Concat(options.CurrentValue.RetiringRoutes).Where(r => r.Fingerprint() == pinned);

    public bool IsValid(EmailRoute route) => IsValid(route, environment);

    internal static bool IsValid(EmailRoute route, IHostEnvironment environment)
    {
        return route.IsValidEndpoint(environment) && Name().IsMatch(route.Purpose) &&
            (route.Purpose == "SharedEmail"
                ? route.SenderProfile == "default" || AppriseEmailAdapter.IsMailbox(route.SenderProfile)
                : Name().IsMatch(route.SenderProfile))
            && (route.Policy is EmailPolicy.Guest or EmailPolicy.Required && route.NotificationType is null ||
                route.Policy == EmailPolicy.Preference && route.NotificationType is not null && Name().IsMatch(route.NotificationType));
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}\z")]
    private static partial Regex Name();
}
