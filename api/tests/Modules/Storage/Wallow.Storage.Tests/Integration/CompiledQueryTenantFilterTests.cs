using Wallow.Shared.Kernel.Identity;
using Wallow.Storage.Domain.Entities;
using Wallow.Storage.Domain.Enums;
using Wallow.Storage.Infrastructure.Persistence;
using Wallow.Storage.Infrastructure.Persistence.Repositories;
using Wallow.Tests.Common.Bases;
using Wallow.Tests.Common.Fixtures;

namespace Wallow.Storage.Tests.Integration;

/// <summary>
/// Checks that compiled queries use the executing context's current tenant.
/// Covers separate contexts and separate leases of one pooled context, guarding against
/// filters that retain the tenant from model creation or an earlier execution.
/// </summary>
[Collection("PostgresDatabase")]
[Trait("Category", "Integration")]
[Trait("Category", "CrossTenant")]
public sealed class CompiledQueryTenantFilterTests(PostgresContainerFixture fixture)
    : DbContextIntegrationTestBase<StorageDbContext>(fixture)
{
    private StoredFileRepository _repository = null!;

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        _repository = new StoredFileRepository(DbContext);
    }

    [Fact]
    public async Task GetByIdAsync_CompiledQuery_DoesNotLeakToTheTenantThatWarmedIt()
    {
        StoredFile ownFile = await SeedFileAsync(DbContext, _repository, "warming-tenant.txt");

        TenantId otherTenantId = TenantId.New();
        await using StorageDbContext otherDbContext = CreateDbContextForTenant(otherTenantId);
        StoredFileRepository otherRepository = new(otherDbContext);
        StoredFile otherFile = await SeedFileAsync(otherDbContext, otherRepository, "other-tenant.txt");

        // Query this tenant before attempting the cross-tenant lookup.
        StoredFile? ownLookup = await _repository.GetByIdAsync(ownFile.Id, TestContext.Current.CancellationToken);
        ownLookup.Should().NotBeNull();

        StoredFile? crossTenantLookup = await _repository.GetByIdAsync(otherFile.Id, TestContext.Current.CancellationToken);

        crossTenantLookup.Should().BeNull(
            "the compiled GetByIdAsync query must filter on the executing context's tenant, not leak another tenant's file");
    }

    [Fact]
    public async Task GetByIdAsync_CompiledQuery_RebindsForASecondTenantExecutingIt()
    {
        StoredFile ownFile = await SeedFileAsync(DbContext, _repository, "first-tenant.txt");

        TenantId otherTenantId = TenantId.New();
        await using StorageDbContext otherDbContext = CreateDbContextForTenant(otherTenantId);
        StoredFileRepository otherRepository = new(otherDbContext);
        StoredFile otherFile = await SeedFileAsync(otherDbContext, otherRepository, "second-tenant.txt");

        await _repository.GetByIdAsync(ownFile.Id, TestContext.Current.CancellationToken);

        StoredFile? leakedIntoSecondTenant = await otherRepository.GetByIdAsync(ownFile.Id, TestContext.Current.CancellationToken);
        StoredFile? secondTenantsOwnFile = await otherRepository.GetByIdAsync(otherFile.Id, TestContext.Current.CancellationToken);

        leakedIntoSecondTenant.Should().BeNull(
            "a second tenant reusing the already-compiled query must not inherit the first tenant's filter value");
        secondTenantsOwnFile.Should().NotBeNull(
            "the rebound filter must still match the second tenant's own rows");
    }

    [Fact]
    public async Task GetByIdAsync_CompiledQuery_ReturnsNothingForAnUninvolvedThirdTenant()
    {
        StoredFile firstFile = await SeedFileAsync(DbContext, _repository, "tenant-a.txt");

        TenantId secondTenantId = TenantId.New();
        await using StorageDbContext secondDbContext = CreateDbContextForTenant(secondTenantId);
        StoredFileRepository secondRepository = new(secondDbContext);
        StoredFile secondFile = await SeedFileAsync(secondDbContext, secondRepository, "tenant-b.txt");

        await _repository.GetByIdAsync(firstFile.Id, TestContext.Current.CancellationToken);
        await secondRepository.GetByIdAsync(secondFile.Id, TestContext.Current.CancellationToken);

        await using StorageDbContext thirdDbContext = CreateDbContextForTenant(TenantId.New(), "ThirdTenant");
        StoredFileRepository thirdRepository = new(thirdDbContext);

        StoredFile? firstLeak = await thirdRepository.GetByIdAsync(firstFile.Id, TestContext.Current.CancellationToken);
        StoredFile? secondLeak = await thirdRepository.GetByIdAsync(secondFile.Id, TestContext.Current.CancellationToken);

        firstLeak.Should().BeNull("a tenant with no data must not see the first tenant's file");
        secondLeak.Should().BeNull("a tenant with no data must not see the second tenant's file");
    }

    [Fact]
    public async Task GetByIdAsync_CompiledQuery_TracksEachNewLeaseOfTheSameInstance()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using StoragePool pool = new(ConnectionString);
        StoredFile firstFile;
        StorageDbContext first;
        await using (pool.Rent(TestTenantId, null, string.Empty, out first))
        {
            StoredFileRepository firstRepository = new(first);
            firstFile = await SeedFileAsync(first, firstRepository, "lease-one.txt");
            (await firstRepository.GetByIdAsync(firstFile.Id, ct)).Should().NotBeNull();
        }

        await using (pool.Rent(TenantId.New(), null, string.Empty, out StorageDbContext second))
        {
            second.Should().BeSameAs(first);
            StoredFileRepository secondRepository = new(second);
            StoredFile secondFile = await SeedFileAsync(second, secondRepository, "lease-two.txt");
            (await secondRepository.GetByIdAsync(firstFile.Id, ct)).Should().BeNull();
            (await secondRepository.GetByIdAsync(secondFile.Id, ct)).Should().NotBeNull();
        }
    }

    private static async Task<StoredFile> SeedFileAsync(
        StorageDbContext context,
        StoredFileRepository repository,
        string fileName)
    {
        StorageBucket bucket = StorageBucket.Create(context.CurrentTenantId, $"bucket-{Guid.NewGuid():N}", access: AccessLevel.Public);
        context.Buckets.Add(bucket);
        await context.SaveChangesAsync();

        StoredFile file = StoredFile.Create(
            context.CurrentTenantId,
            bucket.Id,
            fileName,
            "text/plain",
            128,
            $"s3://bucket/{Guid.NewGuid()}/{fileName}",
            Guid.NewGuid());

        repository.Add(file);
        await repository.SaveChangesAsync();
        context.ChangeTracker.Clear();

        return file;
    }
}
