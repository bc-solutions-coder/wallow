using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wallow.Notifications.Application.Channels.InApp.Interfaces;
using Wallow.Notifications.Domain.Channels.InApp.Entities;
using Wallow.Notifications.Domain.Channels.InApp.Identity;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Pagination;

namespace Wallow.Notifications.Infrastructure.Persistence.Repositories;

public sealed class NotificationRepository(NotificationsDbContext context) : INotificationRepository
{

    public async Task<bool> TryInsertAsync(Notification notification, CancellationToken cancellationToken)
    {
        // Wolverine can construct the scoped context before tenant restoration.
        // Delivery creates this row from the restored scope, never from a request body.
        context.SetTenant(TenantScope.Require(notification.TenantId));

        // A prior recipient in the same batch can have committed before a later recipient failed.
        if (await context.Notifications.AnyAsync(row => row.Id == notification.Id, cancellationToken))
        {
            return false;
        }

        context.Notifications.Add(notification);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "PK_notifications" })
        {
            // A concurrent delivery won the race. Other database failures must still retry.
            context.Entry(notification).State = EntityState.Detached;
            return false;
        }
    }

    public void Add(Notification notification)
    {
        context.Notifications.Add(notification);
    }

    public Task<Notification?> GetByIdAsync(NotificationId id, CancellationToken cancellationToken = default)
    {
        return context.Notifications
            .AsTracking()
            .FirstOrDefaultAsync(n => n.Id == id, cancellationToken);
    }

    public async Task<PagedResult<Notification>> GetByUserIdPagedAsync(
        Guid userId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        DateTime utcNow = DateTime.UtcNow;

        IQueryable<Notification> query = context.Notifications
            .Where(n => n.UserId == userId && !n.IsArchived && (n.ExpiresAt == null || n.ExpiresAt > utcNow))
            .OrderByDescending(n => n.CreatedAt);

        int totalCount = await query.CountAsync(cancellationToken);
        List<Notification> items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<Notification>(items, totalCount, page, pageSize);
    }

    public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return context.Notifications
            .Where(n => n.UserId == userId && !n.IsRead)
            .CountAsync(cancellationToken);
    }

    public async Task MarkAllAsReadAsync(Guid userId, DateTime readAt, CancellationToken cancellationToken = default)
    {
        await context.Notifications
            .Where(n => n.UserId == userId && !n.IsRead)
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(n => n.IsRead, true)
                    .SetProperty(n => n.ReadAt, readAt)
                    .SetProperty(n => n.UpdatedAt, readAt),
                cancellationToken);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await context.SaveChangesAsync(cancellationToken);
    }
}
