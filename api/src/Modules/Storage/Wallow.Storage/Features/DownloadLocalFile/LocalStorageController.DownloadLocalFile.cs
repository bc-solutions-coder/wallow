using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Shared.Api.Problems;
using Wallow.Storage.Application.Services;
using Wallow.Storage.Domain.Errors;

namespace Wallow.Storage.Api.Controllers;

public partial class LocalStorageController
{
    /// <summary>
    /// Download the object at a storage key, authorized solely by a presigned download signature.
    /// </summary>
    /// <param name="key">The storage key the presigned URL addresses.</param>
    /// <param name="expires">Unix timestamp (seconds) after which the URL is dead.</param>
    /// <param name="sig">The signature covering the method, key, and expiry.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    [HttpGet("files")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Download(
        [FromQuery] string key,
        [FromQuery] long expires,
        [FromQuery] string sig,
        CancellationToken cancellationToken)
    {
        if (!signer.Validate(LocalPresignedUrlSigner.DownloadMethod, key, expires, sig))
        {
            return InvalidSignature();
        }

        Stream content;
        try
        {
            content = await storageProvider.DownloadAsync(key, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            return this.Problem(StorageErrors.FileNotFound, "No object exists at the requested storage key.");
        }

        if (!_contentTypeProvider.TryGetContentType(key, out string? contentType))
        {
            contentType = DefaultContentType;
        }

        return File(content, contentType);
    }
}
