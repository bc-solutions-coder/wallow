using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wallow.Identity.Application.Interfaces;
using Wallow.Identity.Domain.Errors;
using Wallow.Shared.Kernel.Identity;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Infrastructure.Authorization;

/// <summary>
/// Authenticates <c>X-Api-Key</c> requests. Missing or blank keys leave authentication
/// to the remaining pipeline; invalid keys stop with a 401 response.
/// </summary>
public sealed partial class ApiKeyAuthenticationMiddleware(RequestDelegate next, ILogger<ApiKeyAuthenticationMiddleware> logger)
{
    private const string ApiKeyHeader = "X-Api-Key";

    public async Task InvokeAsync(
        HttpContext context,
        IServiceScopeFactory scopeFactory,
        TenantContext tenantContext)
    {
        string apiKey = context.Request.Headers[ApiKeyHeader].ToString();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            await next(context);
            return;
        }

        // Never combine the key's tenant with a different authenticated principal.
        if (context.User.Identity?.IsAuthenticated == true || context.Request.Headers.ContainsKey("Authorization"))
        {
            await AuthProblemResponse.WriteAsync(context, StatusCodes.Status401Unauthorized, ApiKeysErrors.ApiKeyInvalid);
            return;
        }

        // Validation may query Identity before the tenant is known. Isolate that context
        // so the rest of the request resolves its own context with the authenticated tenant.
        ApiKeyValidationResult result;
        await using (AsyncServiceScope scope = scopeFactory.CreateAsyncScope())
        {
            IApiKeyService service = scope.ServiceProvider.GetRequiredService<IApiKeyService>();
            result = await service.ValidateApiKeyAsync(apiKey, context.RequestAborted);
        }

        if (!result.IsValid)
        {
            LogInvalidApiKeyAttempt(result.Error);
            await AuthProblemResponse.WriteAsync(context, StatusCodes.Status401Unauthorized, ApiKeysErrors.ApiKeyInvalid);
            return;
        }

        LogApiKeyAuthenticated(result.KeyId, result.UserId, result.TenantId);

        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, result.UserId!.Value.ToString()),
            new("sub", result.UserId!.Value.ToString()),
            new("api_key_id", result.KeyId!),
            new("auth_method", "api_key"),
            new("org_id", result.TenantId!.Value.ToString())
        ];

        foreach (string scope in result.Scopes ?? [])
        {
            claims.Add(new Claim("scope", scope));
        }

        ClaimsIdentity identity = new(claims, "ApiKey");
        context.User = new ClaimsPrincipal(identity);

        tenantContext.SetTenant(TenantId.Create(result.TenantId!.Value), $"api-key-{result.KeyId}");

        await next(context);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Invalid API key attempt: {Error}")]
    private partial void LogInvalidApiKeyAttempt(string? error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "API key {KeyId} authenticated for user {UserId} in tenant {TenantId}")]
    private partial void LogApiKeyAuthenticated(string? keyId, Guid? userId, Guid? tenantId);
}
