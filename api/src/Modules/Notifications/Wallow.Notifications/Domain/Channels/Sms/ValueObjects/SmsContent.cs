using System.Text;

namespace Wallow.Notifications.Domain.Channels.Sms.ValueObjects;

internal static class SmsContent
{
    // GSM 03.38 default alphabet and extension table. Count escape pairs and
    // UTF-16 surrogate pairs together when a multipart boundary would split them.
    private const string Basic = "@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?¡" +
        "ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿abcdefghijklmnopqrstuvwxyzäöñüà";
    private const string Extended = "\f^{}\\[~]|€";

    public static int Segments(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 1600 || text.Trim().Length != text.Length ||
            text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\f')) || text.EnumerateRunes().Contains(Rune.ReplacementChar))
        {
            return 0;
        }

        bool gsm = text.All(c => Basic.Contains(c, StringComparison.Ordinal) || Extended.Contains(c, StringComparison.Ordinal));
        int total = 0;
        // Budget using the smaller multipart limits for US and Canadian toll-free routes.
        int parts = 1;
        int used = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            int units = gsm ? (Extended.Contains((char)rune.Value, StringComparison.Ordinal) ? 2 : 1) : rune.Utf16SequenceLength;
            if (used + units > (gsm ? 152 : 66))
            {
                parts++;
                used = 0;
            }
            used += units;
            total += units;
        }
        return total <= (gsm ? 160 : 70) ? 1 : parts;
    }
}
