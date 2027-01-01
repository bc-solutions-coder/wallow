using Microsoft.EntityFrameworkCore;
using Wallow.Notifications.Application.Channels.Push.Interfaces;
using Wallow.Notifications.Domain.Channels.Push.Entities;
using Wallow.Notifications.Domain.Channels.Push.Enums;

namespace Wallow.Notifications.Infrastructure.Persistence.Repositories;

public sealed class TenantPushConfigurationRepository(NotificationsDbContext context) : ITenantPushConfigurationRepository
{
    public Task<TenantPushConfiguration?> GetAsync(CancellationToken cancellationToken = default)
    {
        return context.TenantPushConfigurations
            .AsTracking()
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<TenantPushConfiguration?> GetByPlatformAsync(PushPlatform platform, CancellationToken cancellationToken = default)
    {
        return context.TenantPushConfigurations
            .AsTracking()
            .FirstOrDefaultAsync(c => c.Platform == platform, cancellationToken);
    }

    public async Task UpsertAsync(TenantPushConfiguration configuration, CancellationToken cancellationToken = default)
    {
        // Admin reads are tracked. A concurrent delete must fail the version check,
        // never reinsert an old configuration that has since been revoked.
        if (context.Entry(configuration).State == EntityState.Detached)
        {
            context.TenantPushConfigurations.Add(configuration);
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteByPlatformAsync(PushPlatform platform, CancellationToken cancellationToken = default)
    {
        await context.TenantPushConfigurations
            .Where(c => c.Platform == platform)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
