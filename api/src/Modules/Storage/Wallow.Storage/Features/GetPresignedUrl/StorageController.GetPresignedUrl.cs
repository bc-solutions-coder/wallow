using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Api.Contracts.Responses;
using Wallow.Storage.Application.DTOs;
using Wallow.Storage.Application.Queries.GetPresignedUrl;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageController
{
    /// <summary>
    /// Get a temporary file download URL.
    /// </summary>
    /// <remarks>
    /// Requires StorageRead in the current tenant. Returns a signed URL and expiry for an Available file,
    /// without redirecting or returning its bytes. Pending or rejected files are refused; unknown IDs return
    /// 404. Treat the returned URL as an opaque temporary credential for the download.
    /// </remarks>
    /// <param name="expiryMinutes">Requested URL lifetime in minutes; defaults to 60 and is capped by the server's maximum download lifetime.</param>
    /// <param name="id">Stored file identifier.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpGet("files/{id:guid}/presigned-url")]
    [HasPermission(PermissionType.StorageRead)]
    [ProducesResponseType(typeof(PresignedUrlResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPresignedDownloadUrl(
        Guid id,
        [FromQuery] int? expiryMinutes = null,
        CancellationToken cancellationToken = default)
    {
        TimeSpan? expiry = expiryMinutes.HasValue
            ? TimeSpan.FromMinutes(expiryMinutes.Value)
            : null;

        Result<PresignedUrlResult> result = await bus.InvokeAsync<Result<PresignedUrlResult>>(
            new GetPresignedUrlQuery(id, expiry), cancellationToken);

        return result.Map(r => new PresignedUrlResponse(r.Url, r.ExpiresAt))
            .ToActionResult();
    }
}
