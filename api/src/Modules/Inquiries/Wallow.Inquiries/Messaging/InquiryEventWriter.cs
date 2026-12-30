using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Contracts;
using Wallow.Shared.Kernel.Domain;
using Wallow.Shared.Kernel.Identity;
using Wolverine;
using Wolverine.EntityFrameworkCore;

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
        Func<CancellationToken, Task>? beforeSave = null)
        where TId : struct, IStronglyTypedId<TId>
        where TEvent : IntegrationEvent
    {
        TenantId tenant = db.CurrentTenantId;
        if (tenant == default || aggregate.DomainEvents.Single().EventId != message.EventId)
        {
            throw new InvalidOperationException("An inquiry write requires a tenant and its matching domain event.");
        }

        // Wolverine's local queues persist the envelope through the active EF transaction.
        // Keep changes pending until commit so the execution strategy can retry the whole write.
        outbox.Enroll(db);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(ct, async token =>
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(token);
            if (beforeSave is not null)
            {
                await beforeSave(token);
            }

            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, token);
            DeliveryOptions options = new DeliveryOptions().WithHeader("X-Tenant-Id", tenant.Value.ToString());
            await outbox.PublishAsync(message, options);
            await transaction.CommitAsync(token);
        });

        db.ChangeTracker.AcceptAllChanges();
        aggregate.ClearDomainEvents();
        await outbox.FlushOutgoingMessagesAsync();
    }
}
