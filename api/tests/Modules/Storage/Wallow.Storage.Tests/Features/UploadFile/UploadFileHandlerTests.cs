using Microsoft.Extensions.Logging;
using Wallow.Shared.Contracts.Storage;
using Wallow.Shared.Contracts.Storage.Commands;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Application.Commands.UploadFile;
using Wallow.Storage.Application.Interfaces;
using Wallow.Storage.Application.Settings;
using Wallow.Storage.Domain.Entities;
using Wallow.Storage.Domain.Errors;
using Wallow.Tests.Common;

#pragma warning disable CA1861 // Inline arrays in test data initializers

namespace Wallow.Storage.Tests.Application;

public class UploadFileHandlerTests
{
    private readonly IStorageBucketRepository _bucketRepository;
    private readonly IStoredFileRepository _fileRepository;
    private readonly IStorageProvider _storageProvider;
    private readonly IFileScanner _fileScanner;
    private readonly IStorageLimitsProvider _limitsProvider;
    private readonly RecordingLogger<UploadFileHandler> _logger = new();
    private readonly UploadFileHandler _handler;

    public UploadFileHandlerTests()
    {
        _bucketRepository = Substitute.For<IStorageBucketRepository>();
        _fileRepository = Substitute.For<IStoredFileRepository>();
        _fileRepository.TryAddWithinQuotaAsync(Arg.Any<StoredFile>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _storageProvider = Substitute.For<IStorageProvider>();
        _fileScanner = Substitute.For<IFileScanner>();
        _fileScanner.ScanAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(FileScanResult.Clean());
        _limitsProvider = Substitute.For<IStorageLimitsProvider>();
        _limitsProvider.GetLimitsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(StorageLimits.Create(50, "*", 1024));
        _handler = new UploadFileHandler(
            _bucketRepository, _fileRepository, _storageProvider, _fileScanner, _limitsProvider, _logger);
    }

    [Fact]
    public async Task Handle_WhenBucketNotFound_ReturnsFailure()
    {

        UploadFileCommand command = CreateCommand();
        _bucketRepository.GetByNameAsync(command.BucketName, Arg.Any<CancellationToken>())
            .Returns((StorageBucket?)null);


        Result<UploadResult> result = await _handler.Handle(command, CancellationToken.None);


        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Contain("NotFound");
    }

    [Fact]
    public async Task Handle_WhenContentTypeNotAllowed_ReturnsFailure()
    {

        StorageBucket bucket = StorageBucket.Create(TenantId.New(), "test-bucket", allowedContentTypes: ["image/*"]);
        UploadFileCommand command = CreateCommand(contentType: "application/pdf");

        _bucketRepository.GetByNameAsync(command.BucketName, Arg.Any<CancellationToken>())
            .Returns(bucket);


        Result<UploadResult> result = await _handler.Handle(command, CancellationToken.None);


        result.IsFailure.Should().BeTrue();
        result.Error.Kind.Should().Be(ErrorKind.Validation);
        result.Error.Message.Should().Contain("Content type");
    }

    [Fact]
    public async Task Handle_WhenFileSizeExceeded_ReturnsFailure()
    {

        StorageBucket bucket = StorageBucket.Create(TenantId.New(), "test-bucket", maxFileSizeBytes: 1000);
        UploadFileCommand command = CreateCommand(sizeBytes: 2000);

        _bucketRepository.GetByNameAsync(command.BucketName, Arg.Any<CancellationToken>())
            .Returns(bucket);


        Result<UploadResult> result = await _handler.Handle(command, CancellationToken.None);


        result.IsFailure.Should().BeTrue();
        result.Error.Kind.Should().Be(ErrorKind.Validation);
        result.Error.Message.Should().Contain("size");
    }

    [Fact]
    public async Task Handle_WhenValid_UploadsFileAndSavesMetadata()
    {

        StorageBucket bucket = StorageBucket.Create(TenantId.New(), "test-bucket");
        UploadFileCommand command = CreateCommand();

        _bucketRepository.GetByNameAsync(command.BucketName, Arg.Any<CancellationToken>())
            .Returns(bucket);
        _storageProvider.UploadAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns("etag-123");


        Result<UploadResult> result = await _handler.Handle(command, CancellationToken.None);


        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeNull();
        result.Value.FileName.Should().Be(command.FileName);
        result.Value.SizeBytes.Should().Be(command.SizeBytes);
        result.Value.ContentType.Should().Be(command.ContentType);

        await _storageProvider.Received(1).UploadAsync(
            Arg.Any<Stream>(),
            Arg.Is<string>(key => key.Contains($"tenant-{command.TenantId}")),
            command.ContentType,
            Arg.Any<CancellationToken>());

        await _fileRepository.Received(1).TryAddWithinQuotaAsync(Arg.Is<StoredFile>(file =>
            file.Id.Value == result.Value.FileId && file.TenantId.Value == command.TenantId && file.UploadedBy == command.UserId),
            1024L * 1024 * 1024, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_StorageKeyFormat_IncludesTenantAndBucket()
    {

        StorageBucket bucket = StorageBucket.Create(TenantId.New(), "invoices");
        Guid tenantId = Guid.NewGuid();
        UploadFileCommand command = CreateCommand(tenantId: tenantId, bucketName: "invoices", path: "2024/02");

        _bucketRepository.GetByNameAsync(command.BucketName, Arg.Any<CancellationToken>())
            .Returns(bucket);
        _storageProvider.UploadAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns("etag");

        string? capturedKey = null;
        _storageProvider.When(x => x.UploadAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(ci => capturedKey = ci.ArgAt<string>(1));


        Result<UploadResult> result = await _handler.Handle(command, CancellationToken.None);


        result.IsSuccess.Should().BeTrue();
        capturedKey.Should().NotBeNull();
        capturedKey.Should().StartWith($"tenant-{tenantId}");
        capturedKey.Should().Contain("invoices");
        capturedKey.Should().Contain("2024/02");
    }

    [Fact]
    public async Task Handle_WhenUploadingDuplicateFile_IsIdempotent()
    {

        StorageBucket bucket = StorageBucket.Create(TenantId.New(), "test-bucket");
        UploadFileCommand command = CreateCommand();

        _bucketRepository.GetByNameAsync(command.BucketName, Arg.Any<CancellationToken>())
            .Returns(bucket);
        _storageProvider.UploadAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns("etag-123");


        Result<UploadResult> result1 = await _handler.Handle(command, CancellationToken.None);
        Result<UploadResult> result2 = await _handler.Handle(command, CancellationToken.None);


        result1.IsSuccess.Should().BeTrue();
        result2.IsSuccess.Should().BeTrue();
        result1.Value.FileName.Should().Be(result2.Value.FileName);
        result1.Value.ContentType.Should().Be(result2.Value.ContentType);
        result1.Value.SizeBytes.Should().Be(result2.Value.SizeBytes);

        await _storageProvider.Received(2).UploadAsync(
            Arg.Any<Stream>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());

        await _fileRepository.Received(2).TryAddWithinQuotaAsync(
            Arg.Any<StoredFile>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenFileScanFails_ReturnsFailureWithThreatName()
    {

        StorageBucket bucket = StorageBucket.Create(TenantId.New(), "test-bucket");
        UploadFileCommand command = CreateCommand();

        _bucketRepository.GetByNameAsync(command.BucketName, Arg.Any<CancellationToken>())
            .Returns(bucket);
        _fileScanner.ScanAsync(Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(FileScanResult.Infected("Trojan.Generic"));


        Result<UploadResult> result = await _handler.Handle(command, CancellationToken.None);


        result.IsFailure.Should().BeTrue();
        result.Error.Kind.Should().Be(ErrorKind.Validation);
        result.Error.Message.Should().Contain("Trojan.Generic");

        await _storageProvider.DidNotReceive().UploadAsync(
            Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenSizeExceedsTenantUploadLimit_ReturnsFailure()
    {
        // Only the tenant limit rejects this size; the bucket has no cap.
        StorageBucket bucket = StorageBucket.Create(TenantId.New(), "test-bucket");
        UploadFileCommand command = CreateCommand(sizeBytes: 2L * 1024 * 1024);

        _bucketRepository.GetByNameAsync(command.BucketName, Arg.Any<CancellationToken>())
            .Returns(bucket);
        _limitsProvider.GetLimitsAsync(command.TenantId, Arg.Any<CancellationToken>())
            .Returns(StorageLimits.Create(1, "*", 1024));


        Result<UploadResult> result = await _handler.Handle(command, CancellationToken.None);


        result.IsFailure.Should().BeTrue();
        result.Error.Kind.Should().Be(ErrorKind.Validation);
        result.Error.Message.Should().Contain("upload limit");
        await _storageProvider.DidNotReceive().UploadAsync(
            Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenExtensionNotInTenantAllowlist_ReturnsFailure()
    {

        StorageBucket bucket = StorageBucket.Create(TenantId.New(), "test-bucket");
        UploadFileCommand command = CreateCommand(fileName: "malicious.exe", contentType: "application/octet-stream");

        _bucketRepository.GetByNameAsync(command.BucketName, Arg.Any<CancellationToken>())
            .Returns(bucket);
        _limitsProvider.GetLimitsAsync(command.TenantId, Arg.Any<CancellationToken>())
            .Returns(StorageLimits.Create(50, "jpg,png,pdf", 1024));


        Result<UploadResult> result = await _handler.Handle(command, CancellationToken.None);


        result.IsFailure.Should().BeTrue();
        result.Error.Kind.Should().Be(ErrorKind.Validation);
        result.Error.Message.Should().Contain("not allowed");
        await _storageProvider.DidNotReceive().UploadAsync(
            Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenTenantQuotaWouldBeExceeded_ReturnsFailure()
    {
        // The upload exceeds the remaining 500 bytes of tenant quota.
        StorageBucket bucket = StorageBucket.Create(TenantId.New(), "test-bucket");
        UploadFileCommand command = CreateCommand(sizeBytes: 1000);

        _bucketRepository.GetByNameAsync(command.BucketName, Arg.Any<CancellationToken>())
            .Returns(bucket);
        _limitsProvider.GetLimitsAsync(command.TenantId, Arg.Any<CancellationToken>())
            .Returns(StorageLimits.Create(50, "*", 1));
        _fileRepository.GetTotalSizeBytesAsync(Arg.Any<CancellationToken>())
            .Returns((1024L * 1024) - 500);


        Result<UploadResult> result = await _handler.Handle(command, CancellationToken.None);


        result.IsFailure.Should().BeTrue();
        result.Error.Kind.Should().Be(ErrorKind.Validation);
        result.Error.Message.Should().Contain("quota");
        await _storageProvider.DidNotReceive().UploadAsync(
            Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_WhenRejectedUploadCleanupFails_ReturnsQuotaErrorAndLogsOnlyFailureType()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        UploadFileCommand command = CreateCommand(path: "private-path");
        await using Stream content = command.Content;
        _bucketRepository.GetByNameAsync(command.BucketName, ct)
            .Returns(StorageBucket.Create(TenantId.Create(command.TenantId), command.BucketName));
        _fileRepository.TryAddWithinQuotaAsync(Arg.Any<StoredFile>(), Arg.Any<long>(), ct).Returns(false);
        _storageProvider.DeleteAsync(Arg.Any<string>(), ct)
            .Returns(Task.FromException(new IOException("private-path?signature=secret")));

        Result<UploadResult> result = await _handler.Handle(command, ct);

        result.Error.Code.Should().Be(StorageErrors.QuotaExceeded.Code);
        await _storageProvider.Received(1).DeleteAsync(Arg.Any<string>(), ct);
        LogEntry log = _logger.Entries.Should().ContainSingle().Which;
        log.Level.Should().Be(LogLevel.Warning);
        log.Message.Should().Contain(nameof(IOException)).And.NotContain("private-path").And.NotContain("secret");
        log.Exception.Should().BeNull();
    }

    [Fact]
    public async Task Handle_WhenRejectedUploadCleanupIsCancelled_PropagatesCancellation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        UploadFileCommand command = CreateCommand();
        await using Stream content = command.Content;
        _bucketRepository.GetByNameAsync(command.BucketName, ct)
            .Returns(StorageBucket.Create(TenantId.Create(command.TenantId), command.BucketName));
        _fileRepository.TryAddWithinQuotaAsync(Arg.Any<StoredFile>(), Arg.Any<long>(), ct).Returns(false);
        _storageProvider.DeleteAsync(Arg.Any<string>(), ct)
            .Returns(Task.FromException(new OperationCanceledException(ct)));

        Func<Task> upload = () => _handler.Handle(command, ct);

        await upload.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_UploadOrCommitFailure_NeverDeletesAnUnverifiedObject(bool providerFails)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        UploadFileCommand command = CreateCommand();
        await using Stream content = command.Content;
        _bucketRepository.GetByNameAsync(command.BucketName, ct)
            .Returns(StorageBucket.Create(TenantId.Create(command.TenantId), command.BucketName));
        if (providerFails)
        {
            _storageProvider.UploadAsync(Arg.Any<Stream>(), Arg.Any<string>(), command.ContentType, ct)
                .Returns(Task.FromException<string>(new IOException("upload failed")));
        }
        else
        {
            _fileRepository.TryAddWithinQuotaAsync(Arg.Any<StoredFile>(), Arg.Any<long>(), ct)
                .Returns(Task.FromException<bool>(new IOException("commit unknown")));
        }

        Func<Task> upload = () => _handler.Handle(command, ct);

        await upload.Should().ThrowAsync<IOException>();
        await _storageProvider.Received(1).UploadAsync(content, Arg.Any<string>(), command.ContentType, ct);
        await _fileRepository.Received(providerFails ? 0 : 1)
            .TryAddWithinQuotaAsync(Arg.Any<StoredFile>(), Arg.Any<long>(), ct);
        await _storageProvider.DidNotReceive().DeleteAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private static UploadFileCommand CreateCommand(
        Guid? tenantId = null,
        string bucketName = "test-bucket",
        string fileName = "test-file.pdf",
        string contentType = "application/pdf",
        long sizeBytes = 1000,
        string? path = null)
    {
        return new UploadFileCommand(
            tenantId ?? Guid.NewGuid(),
            Guid.NewGuid(),
            bucketName,
            fileName,
            contentType,
            new MemoryStream([1, 2, 3]),
            sizeBytes,
            path);
    }
}
