using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text.Json;
using Wallow.Notifications.Domain.Channels.Push.Enums;

namespace Wallow.Notifications.Infrastructure.Delivery;

public sealed class ManagedPushOptions
{
    public bool EnqueueEnabled { get; set; }
    public bool DispatchEnabled { get; set; }
    public Collection<string> AdditionalSelfTestTypes { get; set; } = [];
    public Collection<PushRoute> Routes { get; set; } = [];

    internal bool Allows(string type) => type == "Alert" ||
        type is { Length: > 0 and <= 100 } && type.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') &&
        AdditionalSelfTestTypes.Contains(type);
}

public sealed class PushRoute : AppriseRoute
{
    public string Profile { get; set; } = "";
    public PushPlatform Platform { get; set; }
    public string ProjectId { get; set; } = "";
    public string BundleId { get; set; } = "";
    public string Environment { get; set; } = "";

    internal string Fingerprint() => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
    {
        TenantId,
        Platform,
        Profile,
        Revision,
        Origin,
        ConfigurationKey,
        Tag,
        Username,
        ProjectId,
        BundleId,
        Environment,
        RejectsBeforeSendOn429
    })));
}
