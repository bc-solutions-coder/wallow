using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Wallow.Shared.Infrastructure.Core.Persistence;
using Wallow.Shared.Infrastructure.Settings;
using Wallow.Storage.Domain.Entities;
using Wallow.Storage.Domain.Enums;
using Wallow.Storage.Infrastructure.Modules;

namespace Wallow.Storage.Infrastructure.Persistence;

public sealed class StorageDbContext : TenantAwareDbContext<StorageDbContext>
{
    public DbSet<StorageBucket> Buckets => Set<StorageBucket>();
    public DbSet<StoredFile> Files => Set<StoredFile>();
    public DbSet<TenantSettingEntity> TenantSettings => Set<TenantSettingEntity>();
    public DbSet<UserSettingEntity> UserSettings => Set<UserSettingEntity>();

    public StorageDbContext(DbContextOptions<StorageDbContext> options)
        : base(options)
    {
        ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(StorageModule.Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(StorageDbContext).Assembly);
        modelBuilder.ApplySettingsConfigurations();

        ApplyTenantQueryFilters(modelBuilder);
        modelBuilder.Entity<StorageBucket>().HasQueryFilter("StorageAccess",
            b => b.OwnerSubject == "" || b.OwnerSubject == CurrentSubject);
        modelBuilder.Entity<StoredFile>().HasQueryFilter("StorageAccess",
            f => f.OwnerSubject == "" || f.OwnerSubject == CurrentSubject);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        CheckStorageOwners();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CheckStorageOwners();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void CheckStorageOwners()
    {
        foreach (EntityEntry entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            switch (entry.Entity)
            {
                case StorageBucket bucket:
                    if ((bucket.Access == AccessLevel.Private) != (bucket.OwnerSubject.Length > 0))
                    {
                        throw new InvalidOperationException("A private bucket needs a verified owner.");
                    }

                    Verify(entry, bucket.OwnerSubject);
                    break;
                case StoredFile file:
                    Verify(entry, file.OwnerSubject);
                    break;
            }
        }

        void Verify(EntityEntry entry, string subject)
        {
            if ((subject.Length != 0 && !string.Equals(subject, CurrentSubject, StringComparison.Ordinal))
                || (entry.State != EntityState.Added && !Equals(entry.Property(nameof(StorageBucket.OwnerSubject)).OriginalValue, subject)))
            {
                throw new InvalidOperationException("Storage write is outside the verified owner.");
            }
        }
    }
}
