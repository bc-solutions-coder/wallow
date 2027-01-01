using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Wallow.Notifications.Application.Channels.Email.Interfaces;
using Wallow.Notifications.Domain.Channels.Email.Entities;
using Wallow.Notifications.Domain.Channels.Email.Enums;

namespace Wallow.Notifications.Infrastructure.Persistence.Repositories;

public sealed class EmailMessageRepository(NotificationsDbContext context, IDataProtectionProvider protection) : IEmailMessageRepository
{

    public void Add(EmailMessage emailMessage)
    {
        LegacyMail.Protect(emailMessage, protection);
        context.EmailMessages.Add(emailMessage);
    }

    public async Task<IReadOnlyList<EmailMessage>> GetPendingAsync(int limit, CancellationToken cancellationToken = default)
    {
        return await context.EmailMessages
            .AsTracking()
            .Where(e => e.OperationId == null && e.Status == EmailStatus.Pending)
            .OrderBy(e => e.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<EmailMessage>> GetFailedRetryableAsync(int maxRetries, int limit, CancellationToken cancellationToken = default)
    {
        return await context.EmailMessages
            .AsTracking()
            .Where(e => e.OperationId == null && e.Status == EmailStatus.Failed && e.RetryCount < maxRetries &&
                (e.To != null || e.ProtectedRecipient != null))
            .OrderBy(e => e.RetryCount)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await context.SaveChangesAsync(cancellationToken);
    }
}
