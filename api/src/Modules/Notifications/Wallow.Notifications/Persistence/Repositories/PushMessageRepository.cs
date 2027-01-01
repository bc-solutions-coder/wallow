using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Persistence.Repositories;

public sealed class PushMessageRepository(NotificationsDbContext context, ITenantContext tenantContext,
    IDataProtectionProvider protection) : IPushMessageRepository
{
    private sealed record Payload(string Title, string Body, string? ClickPath)
    {
        public override string ToString() => "[Push message]";
    }

    private IDataProtector Protector(PushMessage message) =>
        protection.CreateProtector("Wallow.DirectPush.v1", message.TenantId.Value.ToString("N"),
            message.Id.Value.ToString("N"), message.RecipientId.Value.ToString("N"));

    public async Task<PushMessage?> GetByIdAsync(PushMessageId id, CancellationToken cancellationToken = default)
    {
        context.SetTenant(TenantScope.Require(tenantContext.TenantId));
        PushMessage? message = await context.PushMessages
            .AsTracking()
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (message is { Title: "[protected]" } && message.Body.StartsWith("v1.", StringComparison.Ordinal))
        {
            string json = Protector(message).Unprotect(message.Body[3..]);
            Payload payload = JsonSerializer.Deserialize<Payload>(json) ?? throw new CryptographicException();
            message.RevealContent(payload.Title, payload.Body, payload.ClickPath);
        }
        return message;
    }

    public void Add(PushMessage message)
    {
        Payload payload = new(message.Title, message.Body, message.ClickPath);
        message.ProtectContent("v1." + Protector(message).Protect(JsonSerializer.Serialize(payload)));
        context.PushMessages.Add(message);
    }

    public void Update(PushMessage message)
    {
        context.PushMessages.Update(message);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return context.SaveChangesAsync(cancellationToken);
    }
}
