using Wallow.Identity.Api.Controllers;

namespace Wallow.Api.Middleware;

internal sealed class SecurityHeadersMiddleware(RequestDelegate next, IWebHostEnvironment environment)
{
    private readonly bool _isProduction = environment.IsProduction();

    public async Task InvokeAsync(HttpContext context)
    {
        PathString path = context.Request.Path;

        context.Response.OnStarting(() =>
        {
            IHeaderDictionary headers = context.Response.Headers;

            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
            headers["Content-Security-Policy"] = GetContentSecurityPolicy(path, context);

            if (_isProduction)
            {
                headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains; preload";
            }

            return Task.CompletedTask;
        });

        await next(context);
    }

    private static string GetContentSecurityPolicy(PathString path, HttpContext context)
    {
        if (path.HasValue && path.StartsWithSegments("/hangfire"))
        {
            return "default-src 'self'; " +
                   "script-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net; " +
                   "style-src 'self' 'unsafe-inline'";
        }

        if (path.HasValue && path.StartsWithSegments("/scalar"))
        {
            return "default-src 'self'; " +
                   "script-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net; " +
                   "style-src 'self' 'unsafe-inline'; " +
                   "img-src 'self' data:; " +
                   "font-src 'self' data:";
        }

        if (path.HasValue && path.StartsWithSegments("/hubs"))
        {
            return "default-src 'self'; " +
                   "connect-src 'self' ws: wss:";
        }

        // The logout notification page uses an inline redirect script.
        if (path.HasValue && path.StartsWithSegments("/connect"))
        {
            const string policy = "default-src 'self'; " +
                   "script-src 'self' 'unsafe-inline'; " +
                   "style-src 'self' 'unsafe-inline'";

            if ((path.Equals("/connect/logout") || path.Equals("/connect/logout/"))
                && context.Features.Get<LogoutFrameSources>() is { } frames)
            {
                // Only the notification page may frame the clients from this session.
                // Never copy a query parameter or a complete notification URL into CSP.
                string[] origins = frames.Destinations
                    .Where(uri => uri.IsAbsoluteUri && uri.Scheme is "https" or "http"
                        && uri.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6
                        && uri.UserInfo.Length == 0)
                    .Select(uri => new UriBuilder(uri.Scheme, uri.IdnHost, uri.Port).Uri.GetLeftPart(UriPartial.Authority))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                if (origins.Length != 0)
                {
                    return policy + "; frame-src " + string.Join(' ', origins);
                }
            }

            return policy;
        }

        return "default-src 'self'; " +
               "script-src 'self' https://static.cloudflareinsights.com";
    }
}
