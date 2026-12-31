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
    public Collection<EmailRoute> PlatformRoutes { get; set; } = [];
    public bool EnqueueEnabled { get; set; }
    public bool DispatchEnabled { get; set; }
    public Collection<EmailRoute> Routes { get; set; } = [];
}

public sealed class EmailRoute
{
    public Guid TenantId { get; set; }
    public string Purpose { get; set; } = "";
    public string SenderProfile { get; set; } = "";
    public EmailPolicy Policy { get; set; }
    public string? NotificationType { get; set; }
    public bool Enabled { get; set; }
    public string Revision { get; set; } = "";
    public string Origin { get; set; } = "";
    public string ConfigurationKey { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public bool RejectsBeforeSendOn429 { get; set; }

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
    public EmailRoute? Resolve(TenantId tenant, string purpose, string profile, EmailPolicy policy, string? type)
    {
        EmailRoute[] matches = options.CurrentValue.Routes.Where(r => r.TenantId == tenant.Value &&
            r.Purpose == purpose && r.SenderProfile == profile && r.Policy == policy && r.NotificationType == type).Take(2).ToArray();
        if (matches.Length != 1 || tenant == default || tenant == TenantId.Platform)
        {
            return null;
        }

        EmailRoute route = matches[0];
        return IsValid(route) ? route : null;
    }

    internal EmailRoute? ResolvePlatform(string purpose)
    {
        EmailRoute[] matches = options.CurrentValue.PlatformRoutes.Where(r => r.Purpose == purpose &&
            r.TenantId == Guid.Empty && r.SenderProfile == "identity" && r.Policy == EmailPolicy.Required &&
            r.NotificationType is null).Take(2).ToArray();
        return matches.Length == 1 && IsValid(matches[0]) ? matches[0] : null;
    }

    public bool IsValid(EmailRoute route)
    {
        bool isolated = environment.IsEnvironment("Testing") && route.Origin == "http://apprise:8000";
        return (isolated || (Uri.TryCreate(route.Origin, UriKind.Absolute, out Uri? uri) &&
                uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 &&
                route.Origin == uri.GetLeftPart(UriPartial.Authority)))
            && Token().IsMatch(route.ConfigurationKey) && Token().IsMatch(route.Tag)
            && !route.Tag.Equals("all", StringComparison.OrdinalIgnoreCase)
            && Name().IsMatch(route.Username) && !string.IsNullOrWhiteSpace(route.Password)
            && Name().IsMatch(route.Revision) && Name().IsMatch(route.Purpose) &&
            (route.Purpose == "SharedEmail"
                ? route.SenderProfile == "default" || AppriseEmailAdapter.IsMailbox(route.SenderProfile)
                : Name().IsMatch(route.SenderProfile))
            && (route.Policy is EmailPolicy.Guest or EmailPolicy.Required && route.NotificationType is null ||
                route.Policy == EmailPolicy.Preference && route.NotificationType is not null && Name().IsMatch(route.NotificationType));
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}\z")]
    private static partial Regex Name();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9_-]{0,99}\z")]
    private static partial Regex Token();
}
