using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
using Wallow.Notifications.Infrastructure.Services;
using Wallow.Shared.Contracts.Inquiries;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Infrastructure.Delivery;

internal sealed record RecipientSnapshot(EmailDestination Destination, string Purpose, string SenderProfile,
    EmailPolicy Policy, string? NotificationType, InquiryStatusEmail? InquiryStatus = null,
    InquiryCommentEmail? InquiryComment = null, Guid? IdentityOperationId = null,
    InquirySubmittedEmail? InquirySubmitted = null, RenderedMail? Content = null)
{
    public override string ToString() => "[Protected email]";
}

public sealed class EmailEligibility(INotificationPreferenceChecker preferences, IDataProtectionProvider protection, TimeProvider clock,
    IEnumerable<IInquiryStatusReader> readers)
{
    internal async Task<bool> AuthorizesSubmissionAsync(ManagedEmail request, CancellationToken ct)
    {
        if (request.InquirySubmitted is not { } reference || reference.TenantId != request.TenantId.Value ||
            reference.EventId != request.SourceId || readers.SingleOrDefault() is not { } reader)
        {
            return false;
        }

        InquirySubmittedEvent? receipt = await reader.FindSubmissionAsync(reference.TenantId, reference.EventId, ct);
        if (receipt is null)
        {
            return false;
        }

        // Compare the entire operation, including an intentionally empty audience.
        ManagedEmail expected = InquirySubmittedEmail.Create(receipt);
        return request.Destinations.SequenceEqual(expected.Destinations) &&
            request with { Destinations = expected.Destinations } == expected;
    }

    internal async Task<string?> SuppressionAsync(RecipientSnapshot snapshot,
        DateTimeOffset? expiresAt, CancellationToken cancellationToken)
    {
        UserId? user = snapshot.Destination.UserId;
        if (snapshot.Purpose == InquirySubmittedEmail.Purpose)
        {
            if (snapshot.InquirySubmitted is not { } submission || readers.SingleOrDefault() is not { } reader)
            {
                return "inquiry-unavailable";
            }

            InquirySubmittedEvent? receipt = await reader.FindSubmissionAsync(submission.TenantId, submission.EventId, cancellationToken);
            if (receipt is null || receipt.InquiryId != submission.InquiryId ||
                receipt.AdminEmail != snapshot.Destination.Mailbox || user is not null)
            {
                return "inquiry-mismatch";
            }
        }
        if (snapshot.Purpose == InquiryStatusEmail.Purpose)
        {
            if (snapshot.InquiryStatus is not { } reference || readers.SingleOrDefault() is not { } reader)
            {
                return "inquiry-unavailable";
            }

            InquiryStatusReceipt? receipt = await reader.FindAsync(reference.TenantId, reference.TransitionId, cancellationToken);
            if (receipt is null || receipt.Transition.InquiryId != reference.InquiryId ||
                receipt.Transition.SubmitterEmail != snapshot.Destination.Mailbox ||
                (receipt.Transition.SubmitterId is null) != (user is null) ||
                user is not null && (!Guid.TryParse(receipt.Transition.SubmitterId, out Guid original) ||
                    original != user.Value.Value || !Guid.TryParse(receipt.CurrentSubmitterId, out Guid linked) || linked != original))
            {
                return "inquiry-mismatch";
            }

            if (receipt.CurrentSubmitterId is not null)
            {
                if (!Guid.TryParse(receipt.CurrentSubmitterId, out Guid current) || current == Guid.Empty)
                {
                    return "invalid-account";
                }
                user = UserId.Create(current);
            }
        }
        if (snapshot.Purpose == InquiryCommentEmail.Purpose)
        {
            if (snapshot.InquiryComment is not { } comment || readers.SingleOrDefault() is not { } reader)
            {
                return "inquiry-unavailable";
            }
            InquiryCommentReceipt? receipt = await reader.FindCommentAsync(comment.TenantId, comment.TransitionId, cancellationToken);
            if (receipt is null || receipt.Transition.IsInternal || receipt.Transition.InquiryId != comment.InquiryId ||
                receipt.Transition.SubmitterEmail != snapshot.Destination.Mailbox || receipt.Transition.SubmitterUserId != user?.Value)
            {
                return "inquiry-mismatch";
            }
            if (receipt.CurrentSubmitterId is not null)
            {
                if (!Guid.TryParse(receipt.CurrentSubmitterId, out Guid linked) || linked == Guid.Empty ||
                    user is not null && user.Value.Value != linked)
                {
                    return "invalid-account";
                }
                user = UserId.Create(linked);
            }
            else if (user is not null)
            {
                return "inquiry-mismatch";
            }
        }
        if (user is not null && !await preferences.IsChannelEnabledAsync(
            user.Value, ChannelType.Email, snapshot.NotificationType ?? (snapshot.InquiryComment is null ? InquiryStatusEmail.Purpose : InquiryCommentEmail.NotificationType), cancellationToken))
        {
            return "opted-out";
        }
        return expiresAt <= clock.GetUtcNow() ? "expired" : null;
    }

    internal string Protect(RecipientSnapshot snapshot, EmailOperation operation, string key) =>
        "v2." + Protector(operation.TenantId, operation.Id, key, current: true).Protect(JsonSerializer.Serialize(snapshot));

    internal RecipientSnapshot Unprotect(EmailMessage message)
    {
        string data = message.ProtectedRecipient ?? throw new CryptographicException();
        bool current = data.StartsWith("v2.", StringComparison.Ordinal);
        IDataProtector reader = Protector(message.TenantId, message.OperationId!.Value, message.DestinationKey!, current);
        string json = reader.Unprotect(current ? data[3..] : data);
        RecipientSnapshot snapshot = JsonSerializer.Deserialize<RecipientSnapshot>(json) ?? throw new CryptographicException();
        if (current && snapshot is { Content: null, IdentityOperationId: null })
        {
            throw new CryptographicException();
        }
        return snapshot;
    }

    // v1 is read-only during drain. A v1 worker cannot authenticate a v2 snapshot
    // and accidentally send the placeholders in the old subject and body columns.
    private IDataProtector Protector(TenantId tenant, Guid operation, string key, bool current) =>
        protection.CreateProtector(current ? "Wallow.ManagedEmail.v2" : "Wallow.ManagedEmail.v1",
            tenant.Value.ToString("N"), operation.ToString("N"), key);
}

public sealed partial class ManagedEmailQueue(
    IOptionsMonitor<ManagedEmailOptions> options, EmailRoutes routes, IServiceScopeFactory scopes,
    ITenantContext tenant,
    TimeProvider clock, ILogger<ManagedEmailQueue> logger) : IManagedEmailQueue
{
    public async Task<EmailSubmission> EnqueueAsync(ManagedEmail request, CancellationToken cancellationToken)
    {
        if (!options.CurrentValue.EnqueueEnabled)
        {
            // Managed writes are off. The owning module retains the original transition
            // for explicit recovery. Turning the switch on never schedules a backfill.
            LogDisabled(logger, request.SourceId);
            return new(SubmissionStatus.Disabled);
        }
        if (!tenant.IsResolved || tenant.TenantId != request.TenantId ||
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
        if (request.SourceId == Guid.Empty || string.IsNullOrWhiteSpace(request.Purpose) || request.Purpose == "SharedEmail")
        {
            return new(SubmissionStatus.Invalid);
        }

        // Wolverine can construct dependencies before restoring the envelope tenant.
        // Bind a private scope before resolving either EF or the preference checker.
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        using IDisposable binding = scope.ServiceProvider.GetRequiredService<ITenantContextFactory>().CreateScope(request.TenantId);
        NotificationsDbContext db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        EmailEligibility eligibility = scope.ServiceProvider.GetRequiredService<EmailEligibility>();
        EmailSubmission? prior = await FindAsync(db, request, cancellationToken);
        if (prior is not null)
        {
            return prior;
        }

        if (IdentityMail.Owns(request.Purpose) != request.IdentityOperationId.HasValue ||
            (request.SenderProfile == IdentityMail.Sender) != request.IdentityOperationId.HasValue ||
            request.IdentityOperationId is { } operationId && (operationId != request.SourceId ||
                request.ExpiresAt is null || !options.CurrentValue.IdentityEnabled ||
                !await scope.ServiceProvider.GetRequiredService<IdentityMailSource>().AuthorizesAsync(request, cancellationToken)))
        {
            return new(SubmissionStatus.Invalid);
        }

        if (request.Purpose == InquirySubmittedEmail.Purpose &&
            !await eligibility.AuthorizesSubmissionAsync(request, cancellationToken))
        {
            return new(SubmissionStatus.Invalid);
        }

        if (request.Purpose == InquiryStatusEmail.Purpose &&
            (request.InquiryStatus is not { } status || status.TenantId != request.TenantId.Value ||
             status.TransitionId != request.SourceId || request.Destinations.Count != 1 ||
             request.SenderProfile != InquiryStatusEmail.SenderProfile ||
             request.NotificationType != (request.Policy == EmailPolicy.Guest ? null : InquiryStatusEmail.Purpose)))
        {
            return new(SubmissionStatus.Invalid);
        }

        if (request.Purpose == InquiryCommentEmail.Purpose &&
            (request.InquiryComment is not { } comment || comment.TenantId != request.TenantId.Value ||
             comment.TransitionId != request.SourceId || request.Destinations.Count != 1 ||
             request.SenderProfile != InquiryCommentEmail.SenderProfile ||
             request.NotificationType != (request.Policy == EmailPolicy.Guest ? null : InquiryCommentEmail.NotificationType)))
        {
            return new(SubmissionStatus.Invalid);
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

        // A delayed or replayed event never refreshes the lifetime of the content.
        DateTimeOffset latest = request.OccurredAt.AddDays(1);
        DateTimeOffset expires = request.ExpiresAt is { } upstream && upstream < latest ? upstream : latest;
        db.EmailOperations.Add(operation);
        List<EmailStatus> statuses = [];
        foreach ((string address, EmailDestination destination) in recipients)
        {
            RecipientSnapshot snapshot = new(destination, request.Purpose, request.SenderProfile, request.Policy, request.NotificationType,
                request.InquiryStatus, request.InquiryComment, request.IdentityOperationId, request.InquirySubmitted,
                request.IdentityOperationId is null ? new RenderedMail(request.Subject.Trim(), request.Html.Trim()) : null);
            string? suppression = route.Enabled
                ? await eligibility.SuppressionAsync(snapshot, expires, cancellationToken)
                : "route-disabled";
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{operation.Id:N}:{address}")));
            EmailMessage message = EmailMessage.Queue(operation, key, eligibility.Protect(snapshot, operation, key),
                route.Fingerprint(), EmailContent.Redacted(), expires, now, suppression);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Managed email enqueue disabled for source {SourceId}")]
    private static partial void LogDisabled(ILogger logger, Guid sourceId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Managed email submission blocked by tenant or route policy")]
    private static partial void LogBlocked(ILogger logger);
}
