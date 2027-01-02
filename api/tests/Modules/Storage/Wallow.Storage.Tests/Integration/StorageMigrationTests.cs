using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wallow.Shared.Kernel.Identity;
using Wallow.Storage.Domain.Entities;
using Wallow.Storage.Domain.Enums;
using Wallow.Storage.Infrastructure.Persistence;
using Wallow.Tests.Common.Bases;
using Wallow.Tests.Common.Fixtures;

namespace Wallow.Storage.Tests.Integration;

[Trait("Category", "Integration")]
[Trait("Category", "CrossTenant")]
public sealed class StorageMigrationTests(PostgresContainerFixture fixture)
    : DbContextIntegrationTestBase<StorageDbContext>(fixture), IClassFixture<PostgresContainerFixture>
{
    protected override bool UseMigrateAsync => true;

    [Fact]
    public async Task Direct_changes_cannot_move_a_bucket_or_retarget_a_stored_object()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StorageBucket bucket = StorageBucket.Create(TestTenantId, "docs", access: AccessLevel.Public);
        StoredFile file = StoredFile.Create(TestTenantId, bucket.Id, "example.txt", "text/plain", 1,
            $"tenant-{TestTenantId.Value}/docs/{Guid.NewGuid():D}.txt", TestUserId);
        DbContext.AddRange(bucket, file);
        await DbContext.SaveChangesAsync(ct);

        Guid sibling = Guid.NewGuid();
        Func<Task> changeOwner = () => DbContext.Database.ExecuteSqlAsync(
            $"UPDATE storage.buckets SET product_id = {sibling}, partition_id = {sibling} WHERE id = {bucket.Id.Value}", ct);
        Func<Task> changeKey = () => DbContext.Files.Where(f => f.Id == file.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(f => f.StorageKey, "different"), ct);

        (await changeOwner.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
        (await changeKey.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);

        DbContext.ChangeTracker.Clear();
        (await DbContext.Files.SingleAsync(f => f.Id == file.Id, ct)).StorageKey.Should().Be(file.StorageKey);
        (await DbContext.Buckets.SingleAsync(b => b.Id == bucket.Id, ct)).ProductId.Should().BeNull();
    }
}
