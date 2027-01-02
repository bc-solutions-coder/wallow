using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Pagination;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Api.Contracts.Responses;
using Wallow.Storage.Application.DTOs;
using Wallow.Storage.Application.Queries.GetFilesByBucket;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageController
{
    /// <summary>
    /// List files in a storage bucket.
    /// </summary>
    /// <remarks>
    /// Requires StorageRead in the current tenant and product. Private folders require the original actor. Returns a page of file metadata ordered by upload time
    /// descending, optionally filtered by a path prefix, with the total matching count. Includes pending and
    /// rejected uploads; listed metadata does not confirm download availability. Returns 404 if the bucket does
    /// not exist.
    /// </remarks>
    /// <param name="bucket">Name of a visible bucket in the active partition.</param>
    /// <param name="path">Optional prefix of the stored folder path, not an exact folder match; empty or whitespace applies no filter.</param>
    /// <param name="page">One-based page number; defaults to 1.</param>
    /// <param name="pageSize">Number of files per page; defaults to 20.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpGet("files")]
    [HasPermission(PermissionType.StorageRead)]
    [ProducesResponseType(typeof(PagedResult<FileMetadataResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListFiles(
        [FromQuery] string bucket,
        [FromQuery] string? path = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        Result<PagedResult<StoredFileDto>> result = await bus.InvokeAsync<Result<PagedResult<StoredFileDto>>>(
            new GetFilesByBucketQuery(bucket, path, page, pageSize), cancellationToken);

        return result.Map(paged => new PagedResult<FileMetadataResponse>(
                paged.Items.Select(ToFileMetadataResponse).ToList(),
                paged.TotalCount,
                paged.Page,
                paged.PageSize))
            .ToActionResult();
    }
}
