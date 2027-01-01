using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Shared.Kernel.Identity;

namespace Wallow.Notifications.Infrastructure.Delivery;

internal sealed partial class ApprisePushAdapter(AppriseClient client)
{
    // The independent provisioning utility derives the same key. Rotating a
    // profile creates a new locked configuration, never retargets an old one.
    internal static string ConfigurationId(PushRoute route)
    {
        string identity = string.Join('\n', route.TenantId.ToString("N"), route.Tag, route.Profile,
            route.Revision, route.ProjectId, route.BundleId, route.Environment);
        return "wp" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0, 20));
    }

    internal static bool IsValidProfile(PushRoute route)
    {
        if (route.TenantId == Guid.Empty || route.TenantId == TenantId.Platform.Value ||
            !Name().IsMatch(route.Profile ?? "") || !Name().IsMatch(route.Revision ?? "") ||
            route.ConfigurationKey != ConfigurationId(route) || route.Username != route.ConfigurationKey)
        {
            return false;
        }

        return route.Platform switch
        {
            PushPlatform.Fcm => route.Tag == "fcm" && Project().IsMatch(route.ProjectId ?? "") &&
                string.IsNullOrEmpty(route.BundleId) && string.IsNullOrEmpty(route.Environment),
            PushPlatform.Apns => route.Tag == "apns" && route.BundleId is { Length: <= 255 } &&
                Bundle().IsMatch(route.BundleId) && route.Environment is "sandbox" or "production" &&
                string.IsNullOrEmpty(route.ProjectId),
            _ => false
        };
    }

    // Apprise parses lists and treats a leading '#' as a Firebase topic.
    // Enroll only the verified token forms. Never try the other platform.
    internal static bool IsValidToken(PushPlatform platform, string token) =>
        token is { Length: > 0 and <= 1024 } && platform switch
        {
            PushPlatform.Fcm => FirebaseToken().IsMatch(token),
            PushPlatform.Apns => token.Length == 64 && token.All(char.IsAsciiHexDigit),
            _ => false
        };

    internal Task<TransportResult> SendAsync(PushRoute route, DeviceRegistration device,
        PushMessage message, CancellationToken ct)
    {
        if (!IsValidProfile(route) || route.TenantId != device.TenantId.Value || message.TenantId != device.TenantId ||
            device.Platform != route.Platform || device.UserId != message.RecipientId || device.UserId == default)
        {
            return Task.FromResult(new TransportResult(DeliveryStatus.Blocked, "push-route-mismatch"));
        }
        if (!route.Enabled || !device.IsActive)
        {
            return Task.FromResult(new TransportResult(DeliveryStatus.Suppressed, "push-disabled"));
        }
        if (!IsValidToken(device.Platform, device.Token))
        {
            return Task.FromResult(new TransportResult(DeliveryStatus.Failed, "invalid-push-token"));
        }

        // Both plugins trim text. Reject lossy input and reserve space for
        // provider framing within the 4 KiB notification payload budget.
        if (!ValidText(message.Title, 200) || !ValidText(message.Body, 4000) ||
            JsonSerializer.SerializeToUtf8Bytes(new { message.Title, message.Body }).Length > 3968)
        {
            return Task.FromResult(new TransportResult(DeliveryStatus.Failed, "invalid-push-content"));
        }

        // The profile owns project, credentials, Apple topic and environment.
        // A generic 424 is ambiguous and cannot authorize token deactivation.
        return client.NotifyAsync(route, new
        {
            tag = route.Tag,
            template = new { token = device.Token },
            title = message.Title,
            body = message.Body,
            format = "text"
        }, ct);
    }

    private static bool ValidText(string value, int limit) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= limit && value.Trim().Length == value.Length &&
        !value.Any(c => char.IsControl(c) && c is not ('\n' or '\r')) &&
        PushContent.IsValidText(value);

    [GeneratedRegex(@"\A[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}\z", RegexOptions.None, 1000)]
    private static partial Regex Name();

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{4,28}[a-z0-9]\z", RegexOptions.None, 1000)]
    private static partial Regex Project();

    [GeneratedRegex(@"\A[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+\z", RegexOptions.None, 1000)]
    private static partial Regex Bundle();

    [GeneratedRegex(@"\A[A-Za-z0-9_-]+:[A-Za-z0-9_-]+\z", RegexOptions.None, 1000)]
    private static partial Regex FirebaseToken();
}
