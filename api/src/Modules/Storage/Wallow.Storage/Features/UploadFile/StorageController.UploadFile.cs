using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Storage;
using Wallow.Shared.Contracts.Storage.Commands;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Api.Contracts.Responses;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageController
{
    /// <summary>
    /// Upload and validate a file.
    /// </summary>
    /// <remarks>
    /// Requires StorageWrite and an authenticated user in the current tenant. Accepts multipart content for an
    /// existing bucket, validates file signatures and paths, enforces bucket and tenant limits, and scans the
    /// bytes before storage. Returns the saved file metadata only after the file becomes Available; no
    /// completion request is needed. Empty, disallowed, oversized, or unsafe files are rejected, and an unknown
    /// bucket returns 404.
    /// </remarks>
    /// <param name="bucket">Name of an existing bucket in the current tenant.</param>
    /// <param name="path">Optional relative folder path, without traversal sequences or a leading slash.</param>
    /// <param name="isPublic">Whether to mark the file public; defaults to false. Authenticated storage endpoints still require their declared permissions.</param>
    /// <param name="file">File contents and filename supplied as multipart form data.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    [HttpPost("upload")]
    [HasPermission(PermissionType.StorageWrite)]
    [EnableRateLimiting("upload")]
    [RequestSizeLimit(100 * 1024 * 1024)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(UploadResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Upload(
        IFormFile file,
        [FromForm] string bucket,
        [FromForm] string? path = null,
        [FromForm] bool isPublic = false,
        CancellationToken cancellationToken = default)
    {
        if (file.Length == 0)
        {
            ModelState.AddModelError(nameof(file), "The uploaded file is empty.");
            return ValidationProblem(ModelState);
        }

        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId is null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        await using Stream stream = file.OpenReadStream();

        UploadFileCommand command = new(
            tenantContext.TenantId.Value,
            userId.Value,
            bucket,
            file.FileName,
            file.ContentType,
            stream,
            file.Length,
            path,
            isPublic);

        Result<UploadResult> result = await bus.InvokeAsync<Result<UploadResult>>(command, cancellationToken);

        if (!result.IsSuccess)
        {
            return result.ToActionResult();
        }

        return result.Map(ToUploadResponse)
            .ToCreatedResult($"/v1/storage/files/{result.Value.FileId}");
    }
}
