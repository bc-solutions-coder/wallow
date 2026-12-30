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
    /// List the current user's unrevoked API keys.
    /// </summary>
    /// <remarks>
    /// Requires ApiKeyManage. Returns keys owned by the current user in the current tenant, newest first,
    /// including expired keys that have not been revoked. The response contains metadata only and never returns
    /// plaintext keys.
    /// </remarks>
    [HttpGet]
    [HasPermission(PermissionType.ApiKeyManage)]
    [ProducesResponseType(typeof(List<ApiKeyResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListApiKeys(CancellationToken ct)
    {
        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId == null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        Guid tenantId = tenantContext.TenantId.Value;
        IReadOnlyList<ApiKeyMetadata> keys = await apiKeyService.ListApiKeysAsync(userId.Value, tenantId, ct);

        List<ApiKeyResponse> response = keys.Select(k => new ApiKeyResponse(
            KeyId: k.KeyId,
            Name: k.Name,
            Prefix: k.Prefix,
            Scopes: k.Scopes.ToList(),
            CreatedAt: k.CreatedAt,
            ExpiresAt: k.ExpiresAt,
            LastUsedAt: k.LastUsedAt)).ToList();

        return Ok(response);
    }
}
