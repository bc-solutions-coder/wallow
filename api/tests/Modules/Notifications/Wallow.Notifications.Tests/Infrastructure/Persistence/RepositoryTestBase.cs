using Microsoft.EntityFrameworkCore;
using Wallow.Notifications.Infrastructure.Persistence;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Notifications.Tests.Infrastructure.Persistence;

public abstract class RepositoryTestBase : IDisposable
{
    private static readonly TenantId _testTenantId = TenantId.New();
    private bool _disposed;

    protected static TenantId TestTenantId => _testTenantId;

    protected NotificationsDbContext Context { get; }

    protected RepositoryTestBase()
    {
        DbContextOptions<NotificationsDbContext> options = new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;

        Context = new NotificationsDbContext(options);
        Context.SetTenant(_testTenantId);
        // Keep the per-test database alive for relational bulk updates and deletes.
        Context.Database.OpenConnection();
        Context.Database.EnsureCreated();
    }

    protected void SetTenantId<TEntity>(TEntity entity) where TEntity : class, ITenantScoped
    {
        Context.Entry(entity).Property(nameof(ITenantScoped.TenantId)).CurrentValue = _testTenantId;
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing)
            {
                Context.Dispose();
            }

            _disposed = true;
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}
