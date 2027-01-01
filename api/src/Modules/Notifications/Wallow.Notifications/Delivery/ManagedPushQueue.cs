using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Wallow.Notifications.Application.Channels.Push.Commands.SendPush;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;
using Wallow.Notifications.Domain.Delivery;
using Wallow.Notifications.Domain.Errors;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Infrastructure.Persistence.Configurations;
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Results;
using Wallow.Shared.Kernel.Services;

namespace Wallow.Notifications.Infrastructure.Delivery;

internal sealed record PushPayload(string Title, string Body, string? ClickPath)
{
    public override string ToString() => nameof(PushPayload);
}
internal sealed record PushTarget(Guid Version, PushRoute? Native, string? WebCredentials)
{
    public override string ToString() => nameof(PushTarget);
}

internal readonly record struct PushResolution(DeliveryStatus Status, string? Reason, PushTarget? Target = null);

internal sealed class PushPolicy(NotificationsDbContext db, PushProfileCatalog profiles, IEnumerable<IUserQueryService> directory,
    IPushCredentialEncryptor credentials, IDataProtectionProvider protection, IOptionsMonitor<ManagedPushOptions> options)
{
    private IDataProtector Protector(PushOperation operation) => protection.CreateProtector("Wallow.Push.v1",
        db.CurrentTenantId.Value.ToString("N"), operation.SourceId.ToString("N"),
        operation.RecipientId.Value.ToString("N"), operation.NotificationType);

    internal PushPayload Unprotect(PushOperation operation) => JsonSerializer.Deserialize<PushPayload>(
        Protector(operation).Unprotect(operation.ProtectedPayload ?? throw new JsonException())) ?? throw new JsonException();

    internal async Task<bool> AllowsAsync(UserId user, string type, CancellationToken ct) =>
        options.CurrentValue.Allows(type) && directory.Take(2).ToArray() is [var users] &&
        await users.IsActiveMemberAsync(db.CurrentTenantId.Value, user.Value, ct) &&
        !await db.ChannelPreferences.AnyAsync(p =>
            p.UserId == user.Value && p.ChannelType == ChannelType.Push && !p.IsEnabled &&
            (p.NotificationType == "*" || p.NotificationType == type), ct);

    internal PushResolution Resolve(DeviceRegistration device, TenantPushConfiguration? config, string? pinned = null)
    {
        if (config is null)
        {
            return pinned is null
                ? new(DeliveryStatus.Blocked, "missing-configuration")
                : new(DeliveryStatus.Suppressed, "removed-configuration");
        }
        if (config.TenantId != db.CurrentTenantId || config.TenantId != device.TenantId || config.Platform != device.Platform)
        {
            return new(DeliveryStatus.Blocked, "route-mismatch");
        }
        if (!config.IsEnabled || (pinned is not null && pinned != config.RoutingVersion.ToString("N")))
        {
            return new(DeliveryStatus.Suppressed, "route-revoked");
        }
        if (device.Platform != PushPlatform.WebPush)
        {
            if (!ApprisePushAdapter.IsValidToken(device.Platform, device.Token))
            {
                return new(DeliveryStatus.Failed, "invalid-push-token");
            }
            if (profiles.Current(config) is { } route)
            {
                return new(DeliveryStatus.Pending, null, new(config.RoutingVersion, route, null));
            }
            return profiles.IsDisabled(config)
                ? new(DeliveryStatus.Suppressed, "route-disabled")
                : new(DeliveryStatus.Blocked, "profile-unavailable");
        }
        try
        {
            string raw = credentials.Decrypt(config.EncryptedCredentials);
            WebPushCredentials? keys = WebPushCredentials.Parse(raw);
            if (keys is not null && keys.IsValidReplacementFor(null))
            {
                return keys.IsAvailable(device.SigningKeyId)
                    ? new(DeliveryStatus.Pending, null, new(config.RoutingVersion, null, raw))
                    : new(DeliveryStatus.Suppressed, "signer-unavailable");
            }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException)
        {
            // The credential or key ring needs operator attention. Never log the secret.
        }
        return new(DeliveryStatus.Blocked, "credentials-unavailable");
    }

    internal async Task<PushOperation> FreezeAsync(SendPushCommand command, DateTimeOffset now, CancellationToken ct)
    {
        DateTimeOffset expires = command.OccurredAt.AddHours(24);
        List<PushDelivery> deliveries = [];
        if (now < expires && await AllowsAsync(command.RecipientId, command.NotificationType, ct))
        {
            List<DeviceRegistration> devices = await db.DeviceRegistrations.Where(d =>
                d.UserId == command.RecipientId && d.IsActive).ToListAsync(ct);
            Dictionary<PushPlatform, TenantPushConfiguration> configs = await db.TenantPushConfigurations
                .ToDictionaryAsync(c => c.Platform, ct);
            foreach (DeviceRegistration device in devices)
            {
                PushResolution decision = Resolve(device, configs.GetValueOrDefault(device.Platform));
                PushDelivery delivery = new()
                {
                    TenantId = db.CurrentTenantId,
                    SourceId = command.OperationId,
                    RegistrationId = device.Id,
                    Generation = device.Generation,
                    Platform = device.Platform,
                    RouteRevision = decision.Target?.Version.ToString("N"),
                    ExpiresAt = expires
                };
                delivery.Apply(new(decision.Status, decision.Target is null ? null : now, expires, 0, null, decision.Reason));
                deliveries.Add(delivery);
            }
        }

        PushOperation operation = new()
        {
            TenantId = db.CurrentTenantId,
            SourceId = command.OperationId,
            RecipientId = command.RecipientId,
            NotificationType = command.NotificationType,
            CreatedAt = now,
            WebKeysUnavailable = deliveries.Count > 0 &&
                deliveries.All(d => d.Platform == PushPlatform.WebPush && d.Status != DeliveryStatus.Pending)
        };
        if (deliveries.Count > 0)
        {
            db.PushDeliveries.AddRange(deliveries);
            operation.Aggregate(deliveries.Select(d => d.Status));
            if (operation.Outcome == PushOutcome.Pending)
            {
                operation.Queue(Protector(operation).Protect(JsonSerializer.Serialize(
                    new PushPayload(command.Title, command.Body, command.ClickPath))));
            }
        }
        return operation;
    }
}

public sealed partial class ManagedPushQueue(IServiceScopeFactory scopes, ITenantContext context, ICurrentUserService user,
    IOptionsMonitor<ManagedPushOptions> options, TimeProvider clock, ILogger<ManagedPushQueue> logger) : IManagedPushQueue
{
    public bool Enabled => options.CurrentValue.EnqueueEnabled;

    public async Task<Result> EnqueueAsync(SendPushCommand command, CancellationToken cancellationToken)
    {
        DateTimeOffset now = clock.GetUtcNow();
        if (!context.IsResolved || command.TenantId == default || command.TenantId == TenantId.Platform ||
            command.TenantId != context.TenantId || command.RecipientId == default ||
            command.RecipientId.Value != user.GetCurrentUserId() || command.OperationId == Guid.Empty ||
            command.OccurredAt.Offset != TimeSpan.Zero || command.OccurredAt > now.AddMinutes(5) ||
            !options.CurrentValue.Allows(command.NotificationType))
        {
            return Result.Failure(NotificationsErrors.NotificationAccessDenied);
        }

        Result Receipt(PushOperation receipt) =>
            receipt.RecipientId != command.RecipientId || receipt.NotificationType != command.NotificationType
                ? Result.Failure(NotificationsErrors.NotificationAccessDenied)
                : receipt.WebKeysUnavailable ? Result.Failure(NotificationsErrors.WebPushUnavailable) : Result.Success();

        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(context.TenantId);
        NotificationsDbContext db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        PushOperation? existing = await db.PushOperations.SingleOrDefaultAsync(o => o.SourceId == command.OperationId, cancellationToken);
        if (existing is not null)
        {
            return Receipt(existing);
        }
        if (!Enabled)
        {
            return Result.Failure(NotificationsErrors.NotificationAccessDenied);
        }

        PushPolicy policy = scope.ServiceProvider.GetRequiredService<PushPolicy>();
        PushOperation operation = await policy.FreezeAsync(command, now, cancellationToken);
        db.PushOperations.Add(operation);
        try
        {
            // The receipt and its complete audience commit together, even for an empty audience.
            await db.SaveChangesAsync(cancellationToken);
            if (db.ChangeTracker.Entries<PushDelivery>().Any(e => e.Entity.Status == DeliveryStatus.Blocked))
            {
                LogBlocked(logger, operation.SourceId);
            }
            return Receipt(operation);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: PushOperationConfiguration.Key })
        {
            db.ChangeTracker.Clear();
            return Receipt(await db.PushOperations.SingleAsync(o => o.SourceId == command.OperationId, cancellationToken));
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Push configuration needs attention for operation {OperationId}")]
    private static partial void LogBlocked(ILogger logger, Guid operationId);
}
