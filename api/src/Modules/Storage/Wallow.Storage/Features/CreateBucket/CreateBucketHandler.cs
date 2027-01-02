using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Application.DTOs;
using Wallow.Storage.Application.Interfaces;
using Wallow.Storage.Application.Mappings;
using Wallow.Storage.Domain.Entities;
using Wallow.Storage.Domain.Enums;
using Wallow.Storage.Domain.Errors;
using Wallow.Storage.Domain.ValueObjects;

namespace Wallow.Storage.Application.Commands.CreateBucket;

public sealed class CreateBucketHandler(
    IStorageBucketRepository bucketRepository,
    ITenantContext tenantContext)
{
    public async Task<Result<BucketDto>> Handle(
        CreateBucketCommand command,
        CancellationToken cancellationToken)
    {
        if (!tenantContext.IsResolved || tenantContext.IsMaintenance || tenantContext.IsManagement
            || tenantContext.TenantId == default || string.IsNullOrWhiteSpace(tenantContext.Subject))
        {
            return Result.Failure<BucketDto>(SharedErrors.Forbidden);
        }

        bool exists = await bucketRepository.ExistsByNameAsync(command.Name, cancellationToken);
        if (exists)
        {
            return Result.Failure<BucketDto>(
                new Error(StorageErrors.BucketAlreadyExists, $"Bucket '{command.Name}' already exists"));
        }

        RetentionPolicy? retention = null;
        if (command.RetentionDays.HasValue && command.RetentionAction.HasValue)
        {
            retention = new RetentionPolicy(command.RetentionDays.Value, command.RetentionAction.Value);
        }

        StorageBucket bucket = StorageBucket.Create(
            tenantContext.TenantId,
            command.Name,
            command.Description,
            command.Access,
            command.MaxFileSizeBytes,
            command.AllowedContentTypes,
            retention,
            command.Versioning,
            tenantContext.ProductId,
            command.Access == AccessLevel.Private ? tenantContext.Subject : string.Empty);

        bucketRepository.Add(bucket);
        await bucketRepository.SaveChangesAsync(cancellationToken);

        return Result.Success(bucket.ToDto());
    }
}
