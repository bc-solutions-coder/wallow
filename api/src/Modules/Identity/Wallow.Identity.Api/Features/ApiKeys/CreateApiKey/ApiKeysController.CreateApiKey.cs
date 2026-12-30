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
    /// Create an API key for the current user.
    /// </summary>
    /// <remarks>
    /// Requires a user ID, ApiKeyManage and an organization tenant. Requested scopes must be
    /// recognized and covered by the caller's permissions. The per-user limit counts active keys
    /// across organizations. Store the secret securely. Subsequent reads return metadata only.
    /// </remarks>
    [HttpPost]
    [HasPermission(PermissionType.ApiKeyManage)]
    [ProducesResponseType(typeof(ApiKeyCreatedResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CreateApiKey(
        [FromBody] CreateApiKeyRequest request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            ModelState.AddModelError(nameof(request.Name), "API key name is required.");
            return ValidationProblem(ModelState);
        }

        Guid? userId = currentUserService.GetCurrentUserId();
        if (userId == null)
        {
            return this.Problem(SharedErrors.Unauthenticated);
        }

        Guid tenantId = tenantContext.TenantId.Value;
        if (tenantId == Guid.Empty)
        {
            return this.Problem(ApiKeysErrors.OrganizationRequired);
        }

        if (request.Scopes is { Count: > 0 })
        {
            List<string> invalidScopes = request.Scopes
                .Where(s => !ApiScopes.ValidScopes.Contains(s))
                .ToList();

            if (invalidScopes.Count > 0)
            {
                ModelState.AddModelError(
                    nameof(request.Scopes),
                    $"The following scopes are not valid: {string.Join(", ", invalidScopes)}.");
                return ValidationProblem(ModelState);
            }

            HashSet<string> userPermissions = HttpContext.User.GetPermissions().ToHashSet();

            foreach (string scope in request.Scopes)
            {
                string? requiredPermission = ScopePermissionMapper.MapScopeToPermission(scope);
                if (requiredPermission is not null && !userPermissions.Contains(requiredPermission))
                {
                    return this.Problem(
                        ApiKeysErrors.ScopeExceedsPermissions,
                        $"Scope '{scope}' exceeds your current permissions.");
                }
            }

            // When the caller is a service account, ensure requested scopes are a subset of its permitted scopes
            string? callerClientId = HttpContext.User.GetClientId();
            if (callerClientId is not null && callerClientId.StartsWith("sa-", StringComparison.Ordinal))
            {
                ScopeValidationResult scopeResult = await scopeSubsetValidator.ValidateAsync(callerClientId, request.Scopes, ct);
                if (!scopeResult.IsSuccess)
                {
                    return this.Problem(ApiKeysErrors.ScopeExceedsPermissions, scopeResult.ErrorMessage);
                }
            }
        }

        int maxPerUser = configuration.GetValue("ApiKeys:MaxPerUser", 10);
        int currentCount = await apiKeyService.GetApiKeyCountAsync(userId.Value, ct);
        if (currentCount >= maxPerUser)
        {
            return this.Problem(
                ApiKeysErrors.LimitReached,
                $"You have reached the maximum of {maxPerUser} API keys per user. Revoke an existing key before creating a new one.");
        }

        ApiKeyCreateResult result = await apiKeyService.CreateApiKeyAsync(
            request.Name,
            userId.Value,
            tenantId,
            request.Scopes,
            request.ExpiresAt,
            ct);

        if (!result.Success)
        {
            return this.Problem(ApiKeysErrors.CreateFailed);
        }

        ApiKeyCreatedResponse response = new(
            KeyId: result.KeyId!,
            ApiKey: result.ApiKey!,
            Prefix: result.Prefix!,
            Name: request.Name,
            Scopes: request.Scopes ?? [],
            ExpiresAt: request.ExpiresAt);

        return CreatedAtAction(nameof(ListApiKeys), response);
    }
}
