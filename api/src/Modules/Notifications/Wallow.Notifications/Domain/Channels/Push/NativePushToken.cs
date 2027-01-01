using System.Text.RegularExpressions;
using Wallow.Notifications.Domain.Channels.Push.Enums;

namespace Wallow.Notifications.Domain.Channels.Push;

// Preserve existing single-part registrations for direct Firebase only.
// The Apprise plugin accepts a narrower grammar and interprets lists and topics.
internal static partial class NativePushToken
{
    internal static bool IsApple(string? token) => token is { Length: 64 } && token.All(char.IsAsciiHexDigit);

    internal static bool IsValid(PushPlatform platform, string? token, bool managed = false) => platform switch
    {
        PushPlatform.Apns => IsApple(token),
        PushPlatform.Fcm => token is { Length: > 0 and <= 2048 } && !IsApple(token) &&
            (!managed || (token.Length <= 1024 && token.Contains(':', StringComparison.Ordinal))) &&
            Registration().IsMatch(token),
        _ => false
    };

    [GeneratedRegex(@"\A[A-Za-z0-9_-]+(?::[A-Za-z0-9_-]+)?\z", RegexOptions.None, 1000)]
    private static partial Regex Registration();
}
