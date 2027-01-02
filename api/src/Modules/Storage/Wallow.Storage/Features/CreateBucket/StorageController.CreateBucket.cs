using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Api.Contracts.Requests;
using Wallow.Storage.Api.Contracts.Responses;
using Wallow.Storage.Application.Commands.CreateBucket;
using Wallow.Storage.Application.DTOs;
using Wallow.Storage.Domain.Enums;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageController
{
    /// <summary>
    /// Create a tenant storage bucket.
    /// </summary>
    /// <remarks>
    /// Requires StorageWrite in the current tenant and returns the created bucket configuration. Names must be
    /// lowercase letters or digits with optional internal hyphens and must be unique in this product or tenant-wide partition.
    /// Duplicates return 409. Unrecognized access values default to Private, and retention days require a valid
    /// retention action.
    /// </remarks>
    [HttpPost("buckets")]
    [HasPermission(PermissionType.StorageWrite)]
    [ProducesResponseType(typeof(BucketResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateBucket(
        [FromBody] CreateBucketRequest request,
        CancellationToken cancellationToken)
    {
        AccessLevel access = Enum.TryParse(request.Access, true, out AccessLevel accessLevel)
            ? accessLevel
            : AccessLevel.Private;

        RetentionAction? retentionAction = null;
        if (!string.IsNullOrEmpty(request.RetentionAction) &&
            Enum.TryParse(request.RetentionAction, true, out RetentionAction action))
        {
            retentionAction = action;
        }

        CreateBucketCommand command = new(
            request.Name,
            request.Description,
            access,
            request.MaxFileSizeBytes,
            request.AllowedContentTypes,
            request.RetentionDays,
            retentionAction,
            request.Versioning);

        Result<BucketDto> result = await bus.InvokeAsync<Result<BucketDto>>(command, cancellationToken);

        return result.Map(ToBucketResponse)
            .ToCreatedResult($"/v1/storage/buckets/{request.Name}");
    }
}
