using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Wallow.Notifications.Domain.Channels.Email.Entities;

namespace Wallow.Notifications.Infrastructure.Persistence.Repositories;

internal sealed record LegacyMail(string To, string? From, string Subject, string Body)
{
    public override string ToString() => "[SMTP message]";

    private static IDataProtector Protector(EmailMessage message, IDataProtectionProvider keys) =>
        keys.CreateProtector("Wallow.DirectEmail.v1", message.TenantId.Value.ToString("N"), message.Id.Value.ToString("N"));

    public static void Protect(EmailMessage message, IDataProtectionProvider keys)
    {
        LegacyMail payload = FromPlaintext(message);
        message.ProtectLegacy(Protector(message, keys).Protect(JsonSerializer.Serialize(payload)));
    }

    public static LegacyMail Read(EmailMessage message, IDataProtectionProvider keys) =>
        message.ProtectedRecipient is { } ciphertext
            ? JsonSerializer.Deserialize<LegacyMail>(Protector(message, keys).Unprotect(ciphertext)) ?? throw new CryptographicException()
            : FromPlaintext(message);

    // The v1 direct queue placed the address and content in separate columns.
    private static LegacyMail FromPlaintext(EmailMessage message) =>
        new(message.To?.Value ?? throw new CryptographicException(), message.From?.Value, message.Content.Subject, message.Content.Body);
}
