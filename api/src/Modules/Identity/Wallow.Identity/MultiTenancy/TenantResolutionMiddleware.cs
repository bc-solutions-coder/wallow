using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Serilog.Context;
using Wallow.Identity.Application.Telemetry;
using Wallow.Identity.Infrastructure.Authorization;
using Wallow.Shared.Kernel.Extensions;
using Wallow.Shared.Kernel.Identity.Authorization;
using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Identity.Infrastructure.MultiTenancy;

public partial class TenantResolutionMiddleware(RequestDelegate next, ILogger<TenantResolutionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, ITenantContext tenant)
    {
        bool managementOnly = context.GetEndpoint()?.Metadata.GetMetadata<ManagementOnlyAttribute>() is not null;
        bool managementClient = context.User.GetClientId() == "management";
        bool managementAudience = context.User.HasClaim("aud", "wallow-management");
        bool managementSession = context.User.Identity?.IsAuthenticated == true && managementClient && managementAudience
            && context.User.FindAll("aud").Count() == 1 && !tenant.IsResolved
            && context.User.GetTenantId() is null && context.User.FindFirst("product_id") is null;
        bool userInfo = context.Request.Path.Equals("/connect/userinfo", StringComparison.Ordinal);
        if ((managementOnly && !managementSession)
            || ((managementClient || managementAudience) && !managementOnly && !(userInfo && managementSession)))
        {
            await AuthProblemResponse.WriteAsync(context, StatusCodes.Status403Forbidden,
                "This credential cannot be used on this endpoint.");
            return;
        }

        if (context.User.Identity?.IsAuthenticated == true && !tenant.IsResolved && !managementSession && RequiresOrganization(context))
        {
            LogOrganizationRequired(context.User.GetUserId() ?? "unknown", context.Request.Path.Value ?? "/");
            await AuthProblemResponse.WriteAsync(context, StatusCodes.Status403Forbidden,
                "Select an active organization and authorized product to reach this resource.");
            return;
        }

        if (context.Request.Headers.TryGetValue("X-Tenant-Id", out var requested)
            && (requested.Count != 1 || !Guid.TryParse(requested[0], out Guid target)
                || !tenant.IsResolved || tenant.TenantId.Value != target))
        {
            LogConflictingOwner(context.User.GetUserId() ?? "unknown", context.Request.Path.Value ?? "/");
            await AuthProblemResponse.WriteAsync(context, StatusCodes.Status403Forbidden,
                "A tenant hint cannot change the authorized owner.");
            return;
        }

        Guid? resolvedTenantId = tenant.IsResolved ? tenant.TenantId.Value : null;
        if (resolvedTenantId.HasValue)
        {
            context.Items["TenantId"] = resolvedTenantId.Value.ToString();
            context.Items["TenantName"] = tenant.TenantName;
            IdentityModuleTelemetry.RequestsAuthenticatedTotal.Add(1);
        }

        string? userId = context.User.Identity?.IsAuthenticated == true ? context.User.GetUserId() : null;
        if (userId is not null)
        {
            Activity.Current?.SetTag("enduser.id", userId);
        }

        using (LogContext.PushProperty("TenantId", resolvedTenantId))
        using (LogContext.PushProperty("ProductId", tenant.ProductId))
        using (LogContext.PushProperty("UserId", userId))
        {
            await next(context);
        }
    }

    /// <summary>
    /// Requires organization context unless the endpoint allows anonymous or organization-free access,
    /// or the principal uses the Identity application-cookie scheme.
    /// </summary>
    private static bool RequiresOrganization(HttpContext context)
    {
        if (context.User.Identity?.AuthenticationType == IdentityConstants.ApplicationScheme)
        {
            return false;
        }

        Endpoint? endpoint = context.GetEndpoint();
        return endpoint is not null
            && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
            && endpoint.Metadata.GetMetadata<AllowWithoutOrganizationAttribute>() is null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Organization context required: token for user {UserId} carries no org_id and {RequestPath} is tenant-scoped")]
    private partial void LogOrganizationRequired(string userId, string requestPath);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Conflicting tenant hint for {UserId} at {RequestPath}")]
    private partial void LogConflictingOwner(string userId, string requestPath);
}
