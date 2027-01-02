using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Wallow.Shared.Kernel.Pagination;
using Wallow.Storage.Application.Interfaces;
using Wallow.Storage.Domain.Entities;
using Wallow.Storage.Domain.Identity;

namespace Wallow.Storage.Infrastructure.Persistence.Repositories;

public sealed class StoredFileRepository(StorageDbContext context) : IStoredFileRepository
{
    // A compiled delegate belongs to one EF model. Hosts with different context
    // options (including pooled and non-pooled contexts) can build distinct models.
    private static readonly ConditionalWeakTable<IModel, Func<StorageDbContext, StoredFileId, CancellationToken, Task<StoredFile?>>> _queries = new();

    public Task<StoredFile?> GetByIdAsync(StoredFileId id, CancellationToken cancellationToken = default)
    {
        return _queries.GetValue(context.Model, static _ =>
            EF.CompileAsyncQuery(
                (StorageDbContext ctx, StoredFileId id, CancellationToken _) =>
                    ctx.Files.AsTracking().FirstOrDefault(f => f.Id == id)))(context, id, cancellationToken);
    }

    public async Task<IReadOnlyList<StoredFile>> GetByBucketIdAsync(
        StorageBucketId bucketId,
        string? pathPrefix = null,
        CancellationToken cancellationToken = default)
    {
        IQueryable<StoredFile> query = context.Files
            .Where(f => f.BucketId == bucketId);

        if (!string.IsNullOrWhiteSpace(pathPrefix))
        {
            query = query.Where(f => f.Path != null && f.Path.StartsWith(pathPrefix));
        }

        return await query
            .OrderByDescending(f => f.UploadedAt)
            .ThenBy(f => f.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<PagedResult<StoredFile>> GetByBucketIdPagedAsync(
        StorageBucketId bucketId,
        string? pathPrefix,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        IQueryable<StoredFile> query = context.Files
            .Where(f => f.BucketId == bucketId);

        if (!string.IsNullOrWhiteSpace(pathPrefix))
        {
            query = query.Where(f => f.Path != null && f.Path.StartsWith(pathPrefix));
        }

        int totalCount = await query.CountAsync(cancellationToken);

        List<StoredFile> items = await query
            .OrderByDescending(f => f.UploadedAt)
            .ThenBy(f => f.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<StoredFile>(items, totalCount, page, pageSize);
    }

    public Task<long> GetTotalSizeBytesAsync(CancellationToken cancellationToken = default)
    {
        // PendingValidation and Rejected rows reserve quota until their metadata is deleted.
        // Quota is tenant-wide. This aggregate intentionally includes sibling products
        // and private folders without returning any file metadata to the caller.
        if (context.CurrentTenantId == default)
        {
            throw new InvalidOperationException("Quota requires a verified tenant.");
        }

        return context.Files.IgnoreQueryFilters()
            .Where(f => f.TenantId == context.CurrentTenantId)
            .SumAsync(f => f.SizeBytes, cancellationToken);
    }

    public async Task<bool> TryAddWithinQuotaAsync(StoredFile file, long quotaBytes, CancellationToken cancellationToken)
    {
        if (file.TenantId != context.CurrentTenantId || file.ProductId != context.CurrentProductId
            || (file.OwnerSubject.Length > 0 && file.OwnerSubject != context.CurrentSubject))
        {
            throw new InvalidOperationException("An upload must use the current tenant.");
        }

        // Only metadata participates in retries. The immutable object key belongs to this attempt.
        bool attempted = false;
        bool saved = await context.Database.CreateExecutionStrategy()
            .ExecuteInTransactionAsync(ReserveAsync, CommittedAsync, cancellationToken);
        if (saved)
        {
            context.ChangeTracker.AcceptAllChanges();
        }
        else if (attempted)
        {
            context.Entry(file).State = EntityState.Detached;
        }

        return saved;

        async Task<bool> ReserveAsync(CancellationToken ct)
        {
            if (context.Database.IsNpgsql())
            {
                await context.Database.ExecuteSqlAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended('storage-quota:' || {file.TenantId.Value}, 0))", ct);
            }

            // A connection failure may have hidden the preceding COMMIT. Wait for its lock
            // before deciding the staged object is unreferenced and safe to remove.
            if (attempted && await CommittedAsync(ct))
            {
                return true;
            }

            if (file.SizeBytes > quotaBytes - await GetTotalSizeBytesAsync(ct))
            {
                return false;
            }

            attempted = true;
            Add(file);
            await context.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct);
            return true;
        }

        Task<bool> CommittedAsync(CancellationToken ct) =>
            context.Files.AnyAsync(row => row.Id == file.Id && row.StorageKey == file.StorageKey, ct);
    }

    public void Add(StoredFile file)
    {
        context.Files.Add(file);
    }

    public void Remove(StoredFile file)
    {
        context.Files.Remove(file);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await context.SaveChangesAsync(cancellationToken);
    }
}
