using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Api.Contracts.Responses;
using Wallow.Storage.Application.Commands.CompletePresignedUpload;
using Wallow.Storage.Application.DTOs;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageController
{
    /// <summary>
    /// Complete a direct upload and get its validation status.
    /// </summary>
    /// <remarks>
    /// Requires StorageWrite in the current tenant after the bytes have been PUT to the signed upload URL.
    /// Verifies that the object exists, scans it, and returns Available or Rejected; a successful HTTP response
    /// alone does not mean the scan passed. Repeated calls after PendingValidation return the existing status
    /// without another scan. Returns 404 for an unknown file and rejects completion when the object has not been
    /// uploaded.
    /// </remarks>
    [HttpPost("files/{id:guid}/complete")]
    [HasPermission(PermissionType.StorageWrite)]
    [ProducesResponseType(typeof(CompleteUploadResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CompletePresignedUpload(
        Guid id,
        CancellationToken cancellationToken)
    {
        Result<CompletePresignedUploadResult> result =
            await bus.InvokeAsync<Result<CompletePresignedUploadResult>>(
                new CompletePresignedUploadCommand(id), cancellationToken);

        return result.Map(r => new CompleteUploadResponse(r.FileId, r.Status.ToString()))
            .ToActionResult();
    }
}
