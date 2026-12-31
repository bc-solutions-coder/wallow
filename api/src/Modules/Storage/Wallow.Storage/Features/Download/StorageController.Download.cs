using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Application.DTOs;
using Wallow.Storage.Application.Queries.GetPresignedUrl;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageController
{
    /// <summary>
    /// Redirect to a file download.
    /// </summary>
    /// <remarks>
    /// Requires StorageRead in the current tenant. Returns a 302 redirect to a temporary signed URL for the file
    /// bytes, not a JSON response. Only Available files can be downloaded; pending or rejected files are
    /// refused, and unknown IDs return 404.
    /// </remarks>
    [HttpGet("files/{id:guid}/download")]
    [HasPermission(PermissionType.StorageRead)]
    [ProducesResponseType(StatusCodes.Status302Found)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Download(Guid id, CancellationToken cancellationToken)
    {
        Result<PresignedUrlResult> result = await bus.InvokeAsync<Result<PresignedUrlResult>>(
            new GetPresignedUrlQuery(id), cancellationToken);

        if (result.IsFailure)
        {
            return result.ToActionResult();
        }

        return Redirect(result.Value.Url);
    }
}
