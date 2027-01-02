using Microsoft.EntityFrameworkCore;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Pagination;
using Wallow.Storage.Domain.Entities;
using Wallow.Storage.Domain.Enums;
using Wallow.Storage.Infrastructure.Persistence;
using Wallow.Storage.Infrastructure.Persistence.Repositories;
using Wallow.Tests.Common.Bases;
using Wallow.Tests.Common.Fixtures;

namespace Wallow.Storage.Tests.Integration;

[Collection("PostgresDatabase")]
[Trait("Category", "Integration")]
[Trait("Category", "CrossTenant")]
public sealed class StorageOwnershipTests(PostgresContainerFixture fixture)
    : DbContextIntegrationTestBase<StorageDbContext>(fixture)
{
    private readonly Guid _product = Guid.NewGuid();
    private readonly Guid _sibling = Guid.NewGuid();
    private readonly Guid _actor = Guid.NewGuid();
    private string User => $"user:{_actor:D}";
    private string Machine => $"machine:{_actor:D}";

    [Fact]
    public async Task Reused_context_checks_product_actor_parent_and_tenant_quota_on_each_lease()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using StoragePool pool = new(ConnectionString);
        StorageDbContext first;
        StoredFile original;
        await using (pool.Rent(TestTenantId, _product, User, out first))
        {
            original = await SaveFile(first, "reports", User, ct);
            await SaveFile(first, "project", string.Empty, ct);
            (await new StoredFileRepository(first).GetByIdAsync(original.Id, ct)).Should().NotBeNull();
        }

        // Same Guid, distinct principal type. Only the product-shared folder remains readable.
        await using (pool.Rent(TestTenantId, _product, Machine, out StorageDbContext machine))
        {
            machine.Should().BeSameAs(first);
            (await new StorageBucketRepository(machine).GetByNameAsync("project", ct)).Should().NotBeNull();
            await AssertHidden(machine, original, ct);
        }

        await using (pool.Rent(TestTenantId, _sibling, Machine, out StorageDbContext sibling))
        {
            sibling.Should().BeSameAs(first);
            await AssertHidden(sibling, original, ct);
            StoredFile pending = await SaveFile(sibling, "reports", Machine, ct, pending: true);
            StoredFile rejected = await SaveFile(sibling, "exports", Machine, ct, pending: true);
            rejected.MarkAsRejected();
            await sibling.SaveChangesAsync(ct);
            StoredFileRepository files = new(sibling);
            (await files.GetByIdAsync(pending.Id, ct)).Should().NotBeNull();
            (await files.GetTotalSizeBytesAsync(ct)).Should().Be(4 * 128);
            StoredFile overQuota = StoredFile.Create(TestTenantId, pending.BucketId, "another", "text/plain", 1,
                Guid.NewGuid().ToString(), _actor, productId: _sibling, ownerSubject: Machine);
            (await files.TryAddWithinQuotaAsync(overQuota, 4 * 128, ct)).Should().BeFalse();
        }

        await using (pool.Rent(TestTenantId, null, User, out StorageDbContext tenant))
        {
            await AssertHidden(tenant, original, ct);
            await SaveFile(tenant, "reports", User, ct);
        }

        await using (pool.Rent(TenantId.New(), _product, User, out StorageDbContext other))
        {
            await AssertHidden(other, original, ct);
            (await new StoredFileRepository(other).GetTotalSizeBytesAsync(ct)).Should().Be(0);
        }

        await using (pool.Rent(TestTenantId, _product, User, out StorageDbContext returned))
        {
            StoredFileRepository files = new(returned);
            (await files.GetTotalSizeBytesAsync(ct)).Should().Be(5 * 128);
            PagedResult<StoredFile> result = await files.GetByBucketIdPagedAsync(original.BucketId, "tax/", 1, 5, ct);
            result.TotalCount.Should().Be(1);
            result.Items.Single().Id.Should().Be(original.Id);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Parent_and_detached_updates_must_match_the_current_partition(bool sameProduct)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using StoragePool pool = new(ConnectionString);
        StoredFile original;
        await using (pool.Rent(TestTenantId, _product, User, out StorageDbContext source))
        {
            original = await SaveFile(source, "reports", User, ct);
        }

        Guid product = sameProduct ? _product : _sibling;
        string subject = sameProduct ? Machine : User;
        await using (pool.Rent(TestTenantId, product, subject, out StorageDbContext target))
        {
            StoredFile file = StoredFile.Create(TestTenantId, original.BucketId, "bad", "text/plain", 2,
                Guid.NewGuid().ToString(), _actor, productId: product, ownerSubject: subject);
            target.Files.Add(file);
            Func<Task> save = () => target.SaveChangesAsync(ct);
            await save.Should().ThrowAsync<DbUpdateException>();
            target.ChangeTracker.Clear();

            StoredFile detached = StoredFile.Create(TestTenantId, original.BucketId, "bad", "text/plain", 2,
                original.StorageKey, _actor, productId: product, ownerSubject: subject);
            target.Entry(detached).Property(f => f.Id).CurrentValue = original.Id;
            target.Attach(detached).Property(f => f.FileName).IsModified = true;
            await save.Should().ThrowAsync<DbUpdateConcurrencyException>();
            target.ChangeTracker.Clear();

            target.Files.Remove(detached);
            Action delete = () => target.SaveChanges();
            delete.Should().Throw<DbUpdateConcurrencyException>();
        }

        await using (pool.Rent(TestTenantId, _product, User, out StorageDbContext check))
        {
            (await check.Files.SingleAsync(f => f.Id == original.Id, ct)).FileName.Should().Be("invoice.txt");
        }
    }

    private async Task<StoredFile> SaveFile(StorageDbContext db, string name, string subject, CancellationToken ct, bool pending = false)
    {
        StorageBucket bucket = StorageBucket.Create(db.CurrentTenantId, name,
            access: subject.Length == 0 ? AccessLevel.Public : AccessLevel.Private,
            productId: db.CurrentProductId, ownerSubject: subject);
        string key = Guid.NewGuid().ToString();
        StoredFile file = pending
            ? StoredFile.CreatePendingValidation(db.CurrentTenantId, bucket.Id, "invoice.txt", "text/plain", 128, key,
                _actor, "tax/2027", productId: db.CurrentProductId, ownerSubject: subject)
            : StoredFile.Create(db.CurrentTenantId, bucket.Id, "invoice.txt", "text/plain", 128, key,
                _actor, "tax/2027", productId: db.CurrentProductId, ownerSubject: subject);
        db.AddRange(bucket, file);
        await db.SaveChangesAsync(ct);
        return file;
    }

    private static async Task AssertHidden(StorageDbContext db, StoredFile original, CancellationToken ct)
    {
        StoredFileRepository files = new(db);
        (await new StorageBucketRepository(db).GetByNameAsync("reports", ct)).Should().BeNull();
        (await files.GetByIdAsync(original.Id, ct)).Should().BeNull();
        (await files.GetByBucketIdAsync(original.BucketId, "tax/", ct)).Should().BeEmpty();
        (await files.GetByBucketIdPagedAsync(original.BucketId, "tax/", 1, 5, ct)).TotalCount.Should().Be(0);
        (await db.Files.FromSql($"SELECT * FROM storage.files WHERE id = {original.Id.Value}").AnyAsync(ct)).Should().BeFalse();
        (await db.Files.Where(f => f.Id == original.Id).ExecuteDeleteAsync(ct)).Should().Be(0);
    }
}
