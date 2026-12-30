using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Contracts.Identity;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;
using Wallow.Shared.Kernel.Services;

namespace Wallow.Identity.Api.Controllers;

public sealed partial class ApiKeysController
{
    /// <summary>
    /// Revoke an API key.
    /// </summary>
    /// <remarks>
    /// Requires ApiKeyManage and ownership of the key in the current tenant. Revocation permanently prevents
    /// authentication with the key; repeating a successful revocation returns no content. Returns 404 for an
    /// invalid or unknown key ID or a key owned by another user.
    /// </remarks>
    /// <param name="keyId">Key identifier returned by key creation or listing, not the plaintext API key.</param>
    /// <param name="ct">Cancels the request.</param>
    [HttpDelete("{keyId}")]
    [HasPermission(PermissionType.ApiKeyManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeApiKey(string keyId, CancellationToken ct)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId == null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        bool revoked = await apiKeyService.RevokeApiKeyAsync(keyId, userId.Value, ct);

        if (!revoked)
        {
            return this.Problem(ApiKeysErrors.ApiKeyNotFound);
        }

        return NoContent();
    }
}
