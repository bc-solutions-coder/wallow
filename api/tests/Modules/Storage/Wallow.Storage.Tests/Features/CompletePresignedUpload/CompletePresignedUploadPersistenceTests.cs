using Wallow.Shared.Contracts.Storage;
using Wallow.Storage.Application.Commands.CompletePresignedUpload;
using Wallow.Storage.Application.Interfaces;
using Wallow.Storage.Domain.Entities;
using Wallow.Storage.Domain.Enums;
using Wallow.Storage.Infrastructure.Persistence;
using Wallow.Storage.Infrastructure.Persistence.Repositories;
using Wallow.Tests.Common.Bases;
using Wallow.Tests.Common.Fixtures;

namespace Wallow.Storage.Tests.Features.CompletePresignedUpload;

[Collection("PostgresDatabase")]
[Trait("Category", "Integration")]
public sealed class CompletePresignedUploadPersistenceTests(PostgresContainerFixture fixture)
    : DbContextIntegrationTestBase<StorageDbContext>(fixture)
{
    [Theory]
    [InlineData(FileStatus.Available)]
    [InlineData(FileStatus.Rejected)]
    public async Task ReopeningTheDatabaseKeepsTheScanDecisionAndQuota(FileStatus expected)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        StorageBucket bucket = StorageBucket.Create(TestTenantId, $"upload-{Guid.NewGuid():N}", access: AccessLevel.Public);
        StoredFile file = StoredFile.CreatePendingValidation(
            TestTenantId, bucket.Id, "report.txt", "text/plain", 4, $"{bucket.Id.Value}/report.txt", Guid.NewGuid());
        DbContext.Buckets.Add(bucket);
        DbContext.Files.Add(file);
        await DbContext.SaveChangesAsync(ct);

        StoredFileRepository repository = new(DbContext);
        (await repository.GetTotalSizeBytesAsync(ct)).Should().Be(file.SizeBytes);
        IStorageProvider provider = Substitute.For<IStorageProvider>();
        IFileScanner scanner = Substitute.For<IFileScanner>();
        provider.ExistsAsync(file.StorageKey, ct).Returns(true);
        provider.DownloadAsync(file.StorageKey, ct).Returns(_ => new MemoryStream("test"u8.ToArray()));
        scanner.ScanAsync(Arg.Any<Stream>(), file.FileName, ct).Returns(
            expected == FileStatus.Available ? FileScanResult.Clean() : FileScanResult.Infected("test"));

        CompletePresignedUploadCommand command = new(file.Id.Value);
        CompletePresignedUploadHandler first = new(repository, provider, scanner);
        (await first.Handle(command, ct)).Value.Status.Should().Be(expected);

        await using StorageDbContext reopened = CreateDbContextForTenant(TestTenantId);
        StoredFileRepository persisted = new(reopened);
        CompletePresignedUploadHandler retry = new(persisted, provider, scanner);
        (await retry.Handle(command, ct)).Value.Status.Should().Be(expected);
        (await persisted.GetTotalSizeBytesAsync(ct)).Should().Be(file.SizeBytes);
        await provider.Received(1).DownloadAsync(file.StorageKey, ct);
        await scanner.Received(1).ScanAsync(Arg.Any<Stream>(), file.FileName, ct);
    }
}
