using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Api.Contracts.Responses;
using Wallow.Storage.Application.DTOs;
using Wallow.Storage.Application.Queries.GetFileById;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageController
{
    /// <summary>
    /// Get file metadata.
    /// </summary>
    /// <remarks>
    /// Requires StorageRead in the current tenant and product. Private folders require the original actor. Returns metadata for an existing file, including pending or
    /// rejected uploads, or 404 if the ID is unavailable to this actor. This response does not contain validation status and does
    /// not establish that the file is available for download.
    /// </remarks>
    [HttpGet("files/{id:guid}")]
    [HasPermission(PermissionType.StorageRead)]
    [ProducesResponseType(typeof(FileMetadataResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetFile(Guid id, CancellationToken cancellationToken)
    {
        Result<StoredFileDto> result = await bus.InvokeAsync<Result<StoredFileDto>>(
            new GetFileByIdQuery(id), cancellationToken);

        return result.Map(ToFileMetadataResponse).ToActionResult();
    }
}
