using Wallow.Shared.Kernel.MultiTenancy;

namespace Wallow.Api.Middleware;

/// <summary>Tenant attribution is local to the authenticated request, never ambient baggage.</summary>
internal sealed class TenantBaggageMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ITenantContext tenantContext)
    {
        const string key = "wallow.tenant_id";
        if (tenantContext.IsResolved)
        {
            context.Items[key] = tenantContext.TenantId.Value;
        }
        try { await next(context); }
        finally { context.Items.Remove(key); }
    }
}
