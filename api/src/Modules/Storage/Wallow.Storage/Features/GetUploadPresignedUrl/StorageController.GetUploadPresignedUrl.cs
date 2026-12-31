using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Api.Contracts.Requests;
using Wallow.Storage.Api.Contracts.Responses;
using Wallow.Storage.Application.DTOs;
using Wallow.Storage.Application.Queries.GetUploadPresignedUrl;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageController
{
    /// <summary>
    /// Reserve a file and get a direct upload URL.
    /// </summary>
    /// <remarks>
    /// Requires StorageWrite and an authenticated user in the current tenant. Validates the declared file
    /// metadata against bucket and tenant limits, reserves quota, and returns a file ID plus a signed upload
    /// URL. PUT the bytes to that URL, then call the file completion endpoint and check for Available before
    /// downloading. Uncompleted uploads stay PendingValidation and reserve quota until deleted; URL expiry
    /// defaults to 15 minutes and is capped by server configuration.
    /// </remarks>
    [HttpPost("presigned-upload")]
    [HasPermission(PermissionType.StorageWrite)]
    [ProducesResponseType(typeof(PresignedUploadResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPresignedUploadUrl(
        [FromBody] PresignedUploadRequest request,
        CancellationToken cancellationToken)
    {
        TimeSpan? expiry = request.ExpiryMinutes.HasValue
            ? TimeSpan.FromMinutes(request.ExpiryMinutes.Value)
            : null;

        Guid userId = currentUserService.GetCurrentUserId() ?? Guid.Empty;

        Result<PresignedUploadResult> result = await bus.InvokeAsync<Result<PresignedUploadResult>>(
            new GetUploadPresignedUrlQuery(
                tenantContext.TenantId.Value,
                userId,
                request.BucketName,
                request.FileName,
                request.ContentType,
                request.SizeBytes,
                request.Path,
                expiry),
            cancellationToken);

        return result.Map(r => new PresignedUploadResponse(r.FileId, r.UploadUrl, r.ExpiresAt))
            .ToActionResult();
    }
}
