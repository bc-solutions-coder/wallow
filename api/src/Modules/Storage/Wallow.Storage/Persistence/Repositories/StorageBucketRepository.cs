using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql;
using Wallow.Storage.Application.Interfaces;
using Wallow.Storage.Domain.Entities;
using Wallow.Storage.Domain.Errors;

namespace Wallow.Storage.Infrastructure.Persistence.Repositories;

public sealed class StorageBucketRepository(StorageDbContext context) : IStorageBucketRepository
{
    // A compiled delegate belongs to one EF model. Hosts with different context
    // options (including pooled and non-pooled contexts) can build distinct models.
    private static readonly ConditionalWeakTable<IModel, Func<StorageDbContext, string, CancellationToken, Task<StorageBucket?>>> _queries = new();

    public Task<StorageBucket?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        return _queries.GetValue(context.Model, static _ =>
            EF.CompileAsyncQuery(
                (StorageDbContext ctx, string name, CancellationToken _) =>
                    ctx.Buckets.AsTracking().FirstOrDefault(b => b.Name == name)))(context, name, cancellationToken);
    }

    public Task<bool> ExistsByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        return context.Buckets
            .AnyAsync(b => b.Name == name, cancellationToken);
    }

    public void Add(StorageBucket bucket)
    {
        context.Buckets.Add(bucket);
    }

    public void Remove(StorageBucket bucket)
    {
        context.Buckets.Remove(bucket);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
               { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ix_storage_buckets_partition_name" })
        {
            // A concurrent creator or an invisible private folder can own this name.
            throw new BucketNameConflictException(ex);
        }
    }
}
