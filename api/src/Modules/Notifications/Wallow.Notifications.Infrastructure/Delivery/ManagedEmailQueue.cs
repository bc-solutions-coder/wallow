using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Wallow.Notifications.Application.Channels.Email.Delivery;
using Wallow.Notifications.Application.Preferences.Interfaces;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;
using Wallow.Notifications.Domain.Channels.Email.ValueObjects;
using Wallow.Notifications.Domain.Preferences;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Notifications.Infrastructure.Persistence.Configurations;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Delivery;

internal sealed record RecipientSnapshot(EmailDestination Destination, string Purpose, string SenderProfile,
    EmailPolicy Policy, string? NotificationType);

public sealed class EmailEligibility(INotificationPreferenceChecker preferences, IDataProtectionProvider protection, TimeProvider clock)
{
    internal async Task<string?> SuppressionAsync(RecipientSnapshot snapshot,
        DateTimeOffset? expiresAt, CancellationToken cancellationToken)
    {
        if (snapshot.Policy == EmailPolicy.Preference && !await preferences.IsChannelEnabledAsync(
            snapshot.Destination.UserId!.Value, ChannelType.Email, snapshot.NotificationType!, cancellationToken))
        {
            return "opted-out";
        }
        return expiresAt <= clock.GetUtcNow() ? "expired" : null;
    }

    internal string Protect(RecipientSnapshot snapshot, EmailOperation operation, string key) =>
        Protector(operation.TenantId, operation.Id, key).Protect(JsonSerializer.Serialize(snapshot));

    internal RecipientSnapshot Unprotect(EmailMessage message) =>
        JsonSerializer.Deserialize<RecipientSnapshot>(Protector(message.TenantId, message.OperationId!.Value,
            message.DestinationKey!).Unprotect(message.ProtectedRecipient!))!;

    private IDataProtector Protector(TenantId tenant, Guid operation, string key) =>
        protection.CreateProtector("Wallow.ManagedEmail.v1", tenant.Value.ToString("N"), operation.ToString("N"), key);
}

public sealed partial class ManagedEmailQueue(
    IOptionsMonitor<ManagedEmailOptions> options, EmailRoutes routes, EmailEligibility eligibility,
    ITenantContext tenant, NotificationsDbContext scopedContext, IDbContextFactory<NotificationsDbContext> factory,
    TimeProvider clock, ILogger<ManagedEmailQueue> logger) : IManagedEmailQueue
{
    public async Task<EmailSubmission> EnqueueAsync(ManagedEmail request, CancellationToken cancellationToken)
    {
        if (!options.CurrentValue.EnqueueEnabled)
        {
            return new(SubmissionStatus.Disabled);
        }
        if (!tenant.IsResolved || tenant.TenantId != request.TenantId || scopedContext.CurrentTenantId != request.TenantId ||
            request.TenantId == default || request.TenantId == TenantId.Platform)
        {
            LogBlocked(logger);
            return new(SubmissionStatus.Blocked);
        }

        DateTimeOffset now = clock.GetUtcNow();
        if (request.OccurredAt < now.AddDays(-30) || request.OccurredAt > now.AddMinutes(5))
        {
            return new(SubmissionStatus.OutsideReplayWindow);
        }
        if (request.SourceId == Guid.Empty || string.IsNullOrWhiteSpace(request.Purpose))
        {
            return new(SubmissionStatus.Invalid);
        }

        // A private unit of work keeps an insert conflict from poisoning a caller's change tracker.
        await using NotificationsDbContext db = await factory.CreateDbContextAsync(cancellationToken);
        db.SetTenant(request.TenantId);
        EmailSubmission? prior = await FindAsync(db, request, cancellationToken);
        if (prior is not null)
        {
            return prior;
        }

        EmailRoute? route = routes.Resolve(request.TenantId, request.Purpose, request.SenderProfile,
            request.Policy, request.NotificationType);
        if (route is null)
        {
            LogBlocked(logger);
            return new(SubmissionStatus.Blocked);
        }

        EmailOperation operation = new(request.TenantId, request.SourceId, request.Purpose, request.OccurredAt);
        Dictionary<string, EmailDestination> recipients = new(StringComparer.Ordinal);
        foreach (EmailDestination destination in request.Destinations)
        {
            if (!AppriseEmailAdapter.IsValid(destination.Mailbox, request.Subject, request.Html) ||
                (request.Policy == EmailPolicy.Preference
                    ? destination.UserId is null || destination.UserId.Value == default
                    : destination.UserId is not null))
            {
                return new(SubmissionStatus.Invalid);
            }

            // SMTP local parts are case sensitive. Domain names are not.
            int at = destination.Mailbox.IndexOf('@', StringComparison.Ordinal);
            string normalized = destination.Mailbox[..at] + destination.Mailbox[at..].ToLowerInvariant();
            if (!recipients.TryAdd(normalized, destination) && recipients[normalized].UserId != destination.UserId)
            {
                return new(SubmissionStatus.Invalid);
            }
        }

        db.EmailOperations.Add(operation);
        List<EmailStatus> statuses = [];
        foreach ((string address, EmailDestination destination) in recipients)
        {
            RecipientSnapshot snapshot = new(destination, request.Purpose, request.SenderProfile, request.Policy, request.NotificationType);
            string? suppression = route.Enabled
                ? await eligibility.SuppressionAsync(snapshot, request.ExpiresAt, cancellationToken)
                : "route-disabled";
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{operation.Id:N}:{address}")));
            EmailMessage message = EmailMessage.Queue(operation, key, eligibility.Protect(snapshot, operation, key),
                route.Fingerprint(), EmailContent.Create(request.Subject, request.Html), request.ExpiresAt, now, suppression);
            db.EmailMessages.Add(message);
            statuses.Add(message.Status);
        }

        try
        {
            // One SaveChanges transaction commits the receipt and all recipients, even for an empty set.
            await db.SaveChangesAsync(cancellationToken);
            return new(SubmissionStatus.Recorded, operation.Id, statuses);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: EmailOperationConfiguration.SourceIndex })
        {
            db.ChangeTracker.Clear();
            EmailSubmission? winner = await FindAsync(db, request, cancellationToken);
            if (winner is null)
            {
                throw;
            }
            return winner;
        }
    }

    private static async Task<EmailSubmission?> FindAsync(NotificationsDbContext db, ManagedEmail request, CancellationToken cancellationToken)
    {
        EmailOperation? operation = await db.EmailOperations.SingleOrDefaultAsync(
            o => o.SourceId == request.SourceId && o.Purpose == request.Purpose, cancellationToken);
        if (operation is null)
        {
            return null;
        }

        EmailStatus[] statuses = await db.EmailMessages.Where(m => m.OperationId == operation.Id)
            .OrderBy(m => m.DestinationKey).Select(m => m.Status).ToArrayAsync(cancellationToken);
        return new(SubmissionStatus.Duplicate, operation.Id, statuses);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Managed email submission blocked by tenant or route policy")]
    private static partial void LogBlocked(ILogger logger);
}
