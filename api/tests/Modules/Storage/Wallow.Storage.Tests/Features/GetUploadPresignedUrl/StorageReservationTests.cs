using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Wallow.Shared.Contracts.Storage;
using Wallow.Shared.Contracts.Storage.Commands;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Application.Commands.CompletePresignedUpload;
using Wallow.Storage.Application.Commands.DeleteFile;
using Wallow.Storage.Application.Commands.UploadFile;
using Wallow.Storage.Application.Configuration;
using Wallow.Storage.Application.Interfaces;
using Wallow.Storage.Application.Queries.GetUploadPresignedUrl;
using Wallow.Storage.Application.Services;
using Wallow.Storage.Application.Settings;
using Wallow.Storage.Domain.Entities;
using Wallow.Storage.Domain.Enums;
using Wallow.Storage.Domain.Errors;
using Wallow.Storage.Infrastructure.Configuration;
using Wallow.Storage.Infrastructure.Jobs;
using Wallow.Storage.Infrastructure.Persistence;
using Wallow.Storage.Infrastructure.Persistence.Repositories;
using Wallow.Storage.Infrastructure.Providers;
using Wallow.Tests.Common.Bases;
using Wallow.Tests.Common.Fixtures;

namespace Wallow.Storage.Tests.Features.GetUploadPresignedUrl;

[Collection("PostgresDatabase")]
[Trait("Category", "Integration")]
public sealed class StorageReservationTests(PostgresContainerFixture fixture)
    : DbContextIntegrationTestBase<StorageDbContext>(fixture)
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("wallow-reservation-");
    private readonly Guid _user = Guid.NewGuid();
    private readonly IStorageLimitsProvider _limits = Substitute.For<IStorageLimitsProvider>();
    private const int Bytes = 640 * 1024;

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _directory.Delete(recursive: true);
    }

    [Fact]
    public async Task ReservationCommitsAfterDirectUploadCheck_OnlyOneWriterCanUseTheRemainingBytes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        LocalStorageProvider storage = await SetUpAsync(ct);
        await using StorageDbContext other = CreateDbContextForTenant(TestTenantId);
        IFileScanner scanner = Substitute.For<IFileScanner>();
        TaskCompletionSource scanning = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        scanner.ScanAsync(Arg.Any<Stream>(), Arg.Any<string>(), ct).Returns(async _ =>
        {
            scanning.SetResult();
            await resume.Task.WaitAsync(TimeSpan.FromSeconds(45), ct);
            return FileScanResult.Clean();
        });
        UploadFileHandler direct = new(new StorageBucketRepository(DbContext),
            new StoredFileRepository(DbContext), storage, scanner, _limits, NullLogger<UploadFileHandler>.Instance);
        await using MemoryStream stream = new(new byte[Bytes]);
        UploadFileCommand upload = new(TestTenantId.Value, _user, "docs", "direct.txt", "text/plain", stream, Bytes);
        Task<Result<UploadResult>> pending = direct.Handle(upload, ct);
        await scanning.Task.WaitAsync(TimeSpan.FromSeconds(45), ct);
        try
        {
            (await Reservation(other, storage).Handle(Request(), ct)).IsSuccess.Should().BeTrue();
        }
        finally
        {
            resume.SetResult();
        }

        Result<UploadResult> result = await pending;
        result.IsFailure.Should().BeTrue("the concurrent reservation consumed the available quota");
        result.Error.Code.Should().Be(StorageErrors.QuotaExceeded.Code);
        (await new StoredFileRepository(other).GetTotalSizeBytesAsync(ct)).Should().Be(Bytes);
        (await other.Files.SingleAsync(ct)).Status.Should().Be(FileStatus.PendingValidation);
        _directory.EnumerateFiles("*", SearchOption.AllDirectories).Should().BeEmpty();
    }

    [Fact]
    public async Task SigningFailure_RetainsReservationUntilExplicitDelete()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        LocalStorageProvider storage = await SetUpAsync(ct);
        IStorageProvider failing = Substitute.For<IStorageProvider>();
        failing.GetPresignedUrlAsync(Arg.Any<string>(), Arg.Any<TimeSpan>(), true, ct)
            .Returns(Task.FromException<string>(new IOException("signing unavailable")));

        Func<Task> reserve = () => Reservation(DbContext, failing).Handle(Request(), ct);

        await reserve.Should().ThrowAsync<IOException>();
        await using StorageDbContext other = CreateDbContextForTenant(TestTenantId);
        StoredFile pending = await other.Files.SingleAsync(ct);
        pending.Status.Should().Be(FileStatus.PendingValidation);
        (await Reservation(other, storage).Handle(Request(), ct)).Error.Code.Should().Be(StorageErrors.QuotaExceeded.Code);
        StoredFileRepository repository = new(other);
        DeleteFileHandler delete = new(repository, storage);
        (await delete.Handle(new DeleteFileCommand(pending.Id.Value), ct)).IsSuccess.Should().BeTrue();
        (await repository.GetTotalSizeBytesAsync(ct)).Should().Be(0);
    }

    [Fact]
    public async Task LateCompletion_OverlappingTheSweep_ProtectsThePendingObjectAndScansOnlyOnce()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        LocalStorageProvider storage = await SetUpAsync(ct);
        (await Reservation(DbContext, storage).Handle(Request(), ct)).IsSuccess.Should().BeTrue();
        StoredFile pending = await DbContext.Files.SingleAsync(ct);
        await using MemoryStream stream = new(new byte[Bytes]);
        await storage.UploadAsync(stream, pending.StorageKey, pending.ContentType, ct);
        await using StorageDbContext other = CreateDbContextForTenant(TestTenantId);
        OrphanedObjectSweepJob sweep = new(other, storage, new TwoDaysLater(), NullLogger<OrphanedObjectSweepJob>.Instance);
        IFileScanner scanner = Substitute.For<IFileScanner>();
        scanner.ScanAsync(Arg.Any<Stream>(), pending.FileName, ct).Returns(async _ =>
        {
            (await sweep.ExecuteAsync(ct)).Should().Be(0);
            return FileScanResult.Clean();
        });

        CompletePresignedUploadCommand command = new(pending.Id.Value);
        CompletePresignedUploadHandler complete = new(new StoredFileRepository(DbContext), storage, scanner);
        (await complete.Handle(command, ct)).Value.Status.Should().Be(FileStatus.Available);
        CompletePresignedUploadHandler repeat = new(new StoredFileRepository(other), storage, scanner);
        (await repeat.Handle(command, ct)).Value.Status.Should().Be(FileStatus.Available);
        await scanner.Received(1).ScanAsync(Arg.Any<Stream>(), pending.FileName, ct);
        (await storage.ExistsAsync(pending.StorageKey, ct)).Should().BeTrue();
        (await new StoredFileRepository(other).GetTotalSizeBytesAsync(ct)).Should().Be(Bytes);
    }

    private GetUploadPresignedUrlQuery Request() =>
        new(TestTenantId.Value, _user, "docs", "pending.txt", "text/plain", Bytes);

    private GetUploadPresignedUrlHandler Reservation(StorageDbContext db, IStorageProvider storage) =>
        new(new StorageBucketRepository(db), new StoredFileRepository(db), storage,
            Options.Create(new PresignedUrlOptions()), _limits);

    private async Task<LocalStorageProvider> SetUpAsync(CancellationToken ct)
    {
        DbContext.Buckets.Add(StorageBucket.Create(TestTenantId, "docs", access: AccessLevel.Public));
        await DbContext.SaveChangesAsync(ct);
        _limits.GetLimitsAsync(TestTenantId.Value, ct).Returns(StorageLimits.Create(1, "*", 1));
        return new LocalStorageProvider(Options.Create(new StorageOptions
        {
            Local = new LocalStorageOptions { BasePath = _directory.FullName, BaseUrl = "http://localhost:5001" }
        }), new LocalPresignedUrlSigner());
    }

    private sealed class TwoDaysLater : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddDays(2);
    }
}
