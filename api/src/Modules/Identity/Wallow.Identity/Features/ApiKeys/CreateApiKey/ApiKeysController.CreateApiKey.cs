using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wallow.Identity.Api.Contracts.Requests;
using Wallow.Identity.Api.Contracts.Responses;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Api.Problems;
using Wallow.Shared.Kernel.Errors;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;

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

        ApiKeyCreateResult result = await createApiKey.ExecuteAsync(
            request.Name, userId.Value, tenantId, request.Scopes, request.ExpiresAt,
            User.GetPermissions().ToHashSet(), User.GetClientId(), ct);

        if (!result.Success)
        {
            if (result.Failure == ApiKeyCreationFailure.InvalidScopes)
            {
                ModelState.AddModelError(nameof(request.Scopes), result.Error!);
                return ValidationProblem(ModelState);
            }

            return result.Failure switch
            {
                ApiKeyCreationFailure.InsufficientPermissions => this.Problem(ApiKeysErrors.ScopeExceedsPermissions, result.Error),
                ApiKeyCreationFailure.LimitReached => this.Problem(ApiKeysErrors.LimitReached, result.Error),
                _ => this.Problem(ApiKeysErrors.CreateFailed)
            };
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
