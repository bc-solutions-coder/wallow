using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Api.Contracts.Responses;
using Wallow.Storage.Application.DTOs;
using Wallow.Storage.Application.Queries.GetBucketByName;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageController
{
    /// <summary>
    /// Get a storage bucket by name.
    /// </summary>
    /// <remarks>
    /// Requires StorageRead in the current tenant. Returns the bucket's access level, upload restrictions,
    /// retention policy, and versioning setting. Returns 404 when no bucket with this name exists in the tenant.
    /// </remarks>
    [HttpGet("buckets/{name}")]
    [HasPermission(PermissionType.StorageRead)]
    [ProducesResponseType(typeof(BucketResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetBucket(string name, CancellationToken cancellationToken)
    {
        Result<BucketDto> result = await bus.InvokeAsync<Result<BucketDto>>(
            new GetBucketByNameQuery(name), cancellationToken);

        return result.Map(ToBucketResponse).ToActionResult();
    }
}
