using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Storage;
using Wallow.Storage.Application.Services;
using Wallow.Storage.Domain.Errors;

namespace Wallow.Storage.Api.Controllers;

/// <summary>
/// Serves local presigned URLs. A valid signature over method, key, and expiry
/// is the authorization; no authenticated session is required.
/// Hidden from OpenAPI because callers receive complete URLs from the storage provider.
/// </summary>
[ApiController]
[ApiVersion(1)]
[Route("v{version:apiVersion}/storage/local")]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed partial class LocalStorageController(IStorageProvider storageProvider, LocalPresignedUrlSigner signer) : ControllerBase
{
    private const string DefaultContentType = "application/octet-stream";

    private static readonly FileExtensionContentTypeProvider _contentTypeProvider = new();

    private ProblemResult InvalidSignature() => this.Problem(StorageErrors.SignatureInvalid);
}
