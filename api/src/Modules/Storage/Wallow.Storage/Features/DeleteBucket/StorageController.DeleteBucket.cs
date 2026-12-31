using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Application.Commands.DeleteBucket;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageController
{
    /// <summary>
    /// Delete a storage bucket.
    /// </summary>
    /// <remarks>
    /// Requires StorageWrite in the current tenant. Rejects nonempty buckets unless force is true, which also
    /// deletes their file records and stored objects. Returns no content on success or 404 if the bucket is
    /// unknown.
    /// </remarks>
    /// <param name="force">Whether to delete the bucket and all of its files. Defaults to false.</param>
    /// <param name="name">Name of the bucket to delete.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpDelete("buckets/{name}")]
    [HasPermission(PermissionType.StorageWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteBucket(
        string name,
        [FromQuery] bool force = false,
        CancellationToken cancellationToken = default)
    {
        Result result = await bus.InvokeAsync<Result>(
            new DeleteBucketCommand(tenantContext.TenantId.Value, name, force), cancellationToken);

        if (result.IsSuccess)
        {
            return NoContent();
        }

        return result.ToActionResult();
    }
}
