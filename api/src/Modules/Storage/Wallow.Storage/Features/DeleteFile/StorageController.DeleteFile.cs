using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.Results;
using Wallow.Storage.Application.Commands.DeleteFile;

namespace Wallow.Storage.Api.Controllers;

public partial class StorageController
{
    /// <summary>
    /// Delete a stored file.
    /// </summary>
    /// <remarks>
    /// Requires StorageWrite in the current tenant. Removes the file record and its stored object, including for
    /// pending or rejected uploads, releasing the reserved quota. Returns no content on success or 404 for an
    /// unknown file ID.
    /// </remarks>
    [HttpDelete("files/{id:guid}")]
    [HasPermission(PermissionType.StorageWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        Result result = await bus.InvokeAsync<Result>(
            new DeleteFileCommand(id), cancellationToken);

        if (result.IsSuccess)
        {
            return NoContent();
        }

        return result.ToActionResult();
    }
}
