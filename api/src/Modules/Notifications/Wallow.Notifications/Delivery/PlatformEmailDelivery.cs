using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Contracts;
using Wallow.Shared.Contracts.Identity;

namespace Wallow.Notifications.Infrastructure.Delivery;

public sealed class PlatformEmailDelivery(NotificationsDbContext db, IDataProtectionProvider protection,
    EmailRoutes routes, IOptionsMonitor<ManagedEmailOptions> options, IdentityMailSource source,
    AppriseEmailAdapter adapter, TimeProvider clock)
{
    private sealed record Destination(string Purpose, string Address);

    private IDataProtector Protector(Guid id) =>
        protection.CreateProtector("Wallow.PlatformMail.v1", id.ToString("N"));

    internal async Task EnqueueAsync(IdentityMailReceipt receipt, CancellationToken ct)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (!receipt.Managed || receipt.TenantId is not null ||
            !IdentityMail.Matches(receipt, receipt.OperationId, receipt.Purpose, now) ||
            !AppriseEmailAdapter.IsMailbox(receipt.Recipients.Single()))
        {
            throw new InvalidOperationException("Invalid platform operation.");
        }
        if (await db.PlatformEmails.AnyAsync(m => m.OperationId == receipt.OperationId, ct))
        {
            return;
        }

        EmailRoute route = routes.ResolvePlatform(receipt.Purpose)
            ?? throw new InvalidOperationException("No platform email route.");
        Destination destination = new(receipt.Purpose, receipt.Recipients.Single());
        string snapshot = Protector(receipt.OperationId).Protect(JsonSerializer.Serialize(destination));
        DateTime latest = ((IntegrationEvent)receipt.Event).OccurredAt.AddDays(1);
        DateTime expires = receipt.ExpiresAt < latest ? receipt.ExpiresAt : latest;
        db.PlatformEmails.Add(new PlatformEmail(receipt.OperationId, snapshot, route.Fingerprint(), expires, now, route.Enabled));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "pk_platform_email_messages" })
        {
            db.ChangeTracker.Clear();
        }
    }

    internal async Task DispatchAsync(CancellationToken ct)
    {
        for (int i = 0; i < 4 && Enabled; i++)
        {
            DateTimeOffset now = clock.GetUtcNow();
            PlatformEmail? message = await db.PlatformEmails.AsTracking().Where(m => m.DueAt <= now)
                .OrderBy(m => m.DueAt).ThenBy(m => m.OperationId).FirstOrDefaultAsync(ct);
            if (message is null)
            {
                break;
            }

            try
            {
                message.Apply(message.Progress.Claim(now));
                await db.SaveChangesAsync(ct);
                if (message.Status == EmailStatus.Claimed)
                {
                    await SendAsync(message, ct);
                }
            }
            catch (DbUpdateConcurrencyException)
            {
                // A different worker holds the lease. Never repeat a POST here.
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    private bool Enabled => options.CurrentValue.IdentityEnabled && options.CurrentValue.DispatchEnabled;

    private async Task SendAsync(PlatformEmail message, CancellationToken ct)
    {
        Destination destination;
        try
        {
            string json = Protector(message.OperationId).Unprotect(message.ProtectedDestination);
            destination = JsonSerializer.Deserialize<Destination>(json) ?? throw new JsonException();
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            message.Apply(message.Progress.Complete(DeliveryStatus.Blocked, clock.GetUtcNow(), "recipient-unavailable"));
            await db.SaveChangesAsync(ct);
            return;
        }

        DateTimeOffset now = clock.GetUtcNow();
        if (message.DueAt <= now || !Enabled)
        {
            return;
        }

        if (message.ExpiresAt <= now)
        {
            message.Apply(message.Progress.Complete(DeliveryStatus.Suppressed, now, "expired"));
            await db.SaveChangesAsync(ct);
            return;
        }

        message.Apply(message.Progress.BeginAttempt(now));
        await db.SaveChangesAsync(ct);
        if (!await db.PlatformEmails.AnyAsync(m => m.OperationId == message.OperationId &&
            m.Version == message.Version && m.Status == EmailStatus.Dispatching, ct))
        {
            return;
        }

        RenderedMail? mail;
        try
        {
            mail = await source.ResolveAsync(message.OperationId, null, destination.Purpose,
                new EmailDestination(destination.Address), EmailPolicy.Required, message.ExpiresAt, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            message.Apply(message.Progress.Complete(DeliveryStatus.Blocked, clock.GetUtcNow(), "identity-content-unavailable"));
            await db.SaveChangesAsync(ct);
            return;
        }
        EmailRoute? route = routes.ResolvePlatform(destination.Purpose, message.RouteRevision);
        now = clock.GetUtcNow();
        if (message.DueAt <= now)
        {
            return;
        }

        if (!Enabled)
        {
            message.Apply(message.Progress.PauseBeforeSend(now));
        }
        else if (route is null || route.Fingerprint() != message.RouteRevision)
        {
            message.Apply(message.Progress.Complete(DeliveryStatus.Blocked, now, "route-mismatch"));
        }
        else if (mail is null || message.ExpiresAt <= now || !route.Enabled)
        {
            message.Apply(message.Progress.Complete(DeliveryStatus.Suppressed, now, route.Enabled ? "invalid-operation" : "route-disabled"));
        }
        else
        {
            TransportResult result = await NotificationMetrics.SubmitAsync("identity", message.RouteRevision,
            () => adapter.SendAsync(route, destination.Address, mail.Subject, mail.Body, ct));
            message.Apply(message.Progress.Complete(result.Status, clock.GetUtcNow(), result.Reason, result.RetryAfter));
        }
        await db.SaveChangesAsync(ct);
    }
}
