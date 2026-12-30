using Microsoft.EntityFrameworkCore;
using Wallow.Inquiries.Domain.Entities;
using Wallow.Inquiries.Infrastructure.Persistence;
using Wallow.Shared.Contracts.Identity.Events;

namespace Wallow.Inquiries.Application.EventHandlers;

public static class EmailVerifiedInquiryLinkHandler
{
    public static async Task HandleAsync(
        EmailVerifiedEvent message,
        InquiriesDbContext db,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        if (db.CurrentTenantId == default || (message.TenantId is { } tenant && tenant != db.CurrentTenantId.Value))
        {
            return;
        }

        List<Inquiry> unlinked = await db.Inquiries.AsTracking()
            .Where(row => row.Email == message.Email && row.SubmitterId == null)
            .ToListAsync(ct);

        foreach (Inquiry inquiry in unlinked)
        {
            inquiry.LinkToSubmitter(message.UserId.ToString(), timeProvider);
        }

        // Wolverine commits the tracked changes in the scoped context.
    }
}
