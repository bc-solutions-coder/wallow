using System.Buffers;
using System.Text;

namespace Wallow.Notifications.Domain.Channels.Push;

public static class PushContent
{
    public static bool IsLocalClickPath(string? path) =>
        path is null || (path.Length <= 2048 && path is ['/', ..] && !path.StartsWith("//", StringComparison.Ordinal)
            && !path.Contains('\\', StringComparison.Ordinal) && !path.Any(char.IsControl) && IsValidText(path));

    // A JSON encoder may silently replace unpaired surrogates.
    internal static bool IsValidText(ReadOnlySpan<char> text)
    {
        while (!text.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(text, out _, out int consumed) != OperationStatus.Done)
            {
                return false;
            }
            text = text[consumed..];
        }
        return true;
    }
}
