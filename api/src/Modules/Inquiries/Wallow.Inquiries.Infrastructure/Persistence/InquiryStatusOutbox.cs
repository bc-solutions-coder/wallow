using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wallow.Inquiries.Application.Interfaces;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Domain.Identity;
using Wallow.Shared.Contracts.Inquiries.Events;
using Wallow.Shared.Kernel.Identity;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace Wallow.Inquiries.Infrastructure.Persistence;

public sealed class InquiryStatusOutbox(InquiriesDbContext context, IServiceScopeFactory scopes) : IInquiryStatusOutbox
{
    public async Task<bool> TryCommitAsync(InquiryStatusChangedEvent message, CancellationToken cancellationToken)
    {
        TenantId tenant = context.CurrentTenantId;
        if (tenant == default || tenant.Value != message.TenantId)
        {
            throw new InvalidOperationException("An inquiry transition requires its owning tenant.");
        }

        context.StatusTransitions.Add(new InquiryTransition(message.EventId, tenant, InquiryId.Create(message.InquiryId),
            message.OldStatus, message.NewStatus, message.ChangedAt, message.SubmitterId));
        AsyncServiceScope? attempt = null;
        try
        {
            IDbContextOutbox committed = await context.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(
                operation: async ct =>
                {
                    // A rolled-back publish leaves envelopes buffered in Wolverine. Replace
                    // only the outbox, retaining the tracked inquiry and its original tokens.
                    if (attempt is { } previous)
                    {
                        attempt = null;
                        await previous.DisposeAsync();
                    }

                    attempt = scopes.CreateAsyncScope();
                    IDbContextOutbox outbox = attempt.Value.ServiceProvider.GetRequiredService<IDbContextOutbox>();
                    outbox.Enroll(context);
                    await context.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct);
                    DeliveryOptions options = new DeliveryOptions().WithHeader("X-Tenant-Id", tenant.Value.ToString());
                    await outbox.PublishAsync(message, options);
                    return outbox;
                },
                // A lost commit acknowledgement must not turn a successful write into a conflict.
                verifySucceeded: ct => context.StatusTransitions.AnyAsync(
                    change => change.TenantId == tenant && change.Id == message.EventId, ct),
                cancellationToken: cancellationToken);
            context.ChangeTracker.AcceptAllChanges();
            await committed.FlushOutgoingMessagesAsync();
            return true;
        }
        catch (DbUpdateConcurrencyException ex) when (ex.Entries.Any(entry => entry.Entity is Inquiry))
        {
            context.ChangeTracker.Clear();
            return false;
        }
        finally
        {
            if (attempt is { } current)
            {
                await current.DisposeAsync();
            }
        }
    }
}
