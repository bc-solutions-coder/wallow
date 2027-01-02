using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Contracts;
using Wallow.Shared.Infrastructure.Core.Messaging;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;

namespace Wallow.Inquiries.Messaging;

internal static class InquiryEventWriter
{
    // These commands each raise one fact. Never clear a second, unmapped fact silently.
    public static async Task CommitAsync<TId, TEvent>(
        InquiriesDbContext db,
        IDbContextOutbox outbox,
        AggregateRoot<TId> aggregate,
        TEvent message,
        CancellationToken ct,
        Func<CancellationToken, Task<string?>>? lockAndGetTransactionId = null)
        where TId : struct, IStronglyTypedId<TId>
        where TEvent : IntegrationEvent
    {
        TenantId tenant = db.CurrentTenantId;
        if (tenant == default || aggregate.DomainEvents.Single().EventId != message.EventId)
        {
            throw new InvalidOperationException("An inquiry write requires a tenant and its matching domain event.");
        }

        // EF disposes the failed transaction before verification. A status read cannot
        // distinguish our commit from a concurrent writer making the same transition.
        string? pendingCommit = null;
        try
        {
            await db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(WriteAsync, VerifyCommitAsync, ct);
        }
        catch (Exception ex) when (pendingCommit is not null)
        {
            // An outer Wolverine retry could generate a second submission or comment ID.
            throw new UnconfirmedCommitException(ex);
        }

        db.ChangeTracker.AcceptAllChanges();
        aggregate.ClearDomainEvents();
        try
        {
            await outbox.FlushOutgoingMessagesAsync();
        }
        catch (Exception ex)
        {
            // The row and durable envelopes are committed. Recovery owns delivery now.
            throw new CommittedDispatchException(ex);
        }

        async Task WriteAsync(CancellationToken token)
        {
            outbox.Enroll(db);
            string? transactionId = null;
            if (lockAndGetTransactionId is not null)
            {
                transactionId = await lockAndGetTransactionId(token);
            }
            else if (db.Database.IsNpgsql())
            {
                transactionId = await db.Database.SqlQueryRaw<string>(
                    "SELECT pg_current_xact_id()::text AS \"Value\"").SingleAsync(token);
            }

            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, token);
            DeliveryOptions options = TenantDelivery.For(tenant.Value, db.CurrentProductId);
            await outbox.PublishAsync(message, options);
            pendingCommit = transactionId;
        }

        async Task<bool> VerifyCommitAsync(CancellationToken token)
        {
            if (pendingCommit is not null && await WasCommittedAsync(db, pendingCommit, token))
            {
                return true;
            }

            // The database rolled back the envelopes, but Wolverine still has them buffered.
            if (outbox is DbContextOutbox pending)
            {
                await pending.ClearAllAsync();
            }

            pendingCommit = null;
            return false;
        }
    }

    private static async Task<bool> WasCommittedAsync(InquiriesDbContext db, string transactionId, CancellationToken ct)
    {
        string? status = await db.Database.SqlQuery<string?>(
            $"SELECT pg_xact_status(CAST({transactionId} AS xid8)) AS \"Value\"").SingleAsync(ct);

        return status switch
        {
            "committed" => true,
            "aborted" => false,
            "in progress" => throw new TimeoutException("The inquiry transaction has not finished committing."),
            _ => throw new InvalidOperationException("PostgreSQL could not determine the inquiry transaction outcome.")
        };
    }

    private sealed class CommittedDispatchException(Exception inner)
        : IOException(inner.Message, inner), ITerminalFailure;

    private sealed class UnconfirmedCommitException(Exception inner)
        : IOException("Could not confirm whether the inquiry transaction committed.", inner), ITerminalFailure;
}
