using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Storage.Application.Services;

namespace Wallow.Storage.Api.Controllers;

public partial class LocalStorageController
{
    /// <summary>
    /// Store the request body at a storage key, authorized solely by a presigned upload signature.
    /// </summary>
    /// <param name="key">The storage key the presigned URL addresses.</param>
    /// <param name="expires">Unix timestamp (seconds) after which the URL is dead.</param>
    /// <param name="sig">The signature covering the method, key, and expiry.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpPut("files")]
    [RequestSizeLimit(100 * 1024 * 1024)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Upload(
        [FromQuery] string key,
        [FromQuery] long expires,
        [FromQuery] string sig,
        CancellationToken cancellationToken)
    {
        if (!signer.Validate(LocalPresignedUrlSigner.UploadMethod, key, expires, sig))
        {
            return InvalidSignature();
        }

        await storageProvider.UploadAsync(
            Request.Body,
            key,
            Request.ContentType ?? DefaultContentType,
            cancellationToken);

        return Ok();
    }
}
