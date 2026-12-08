using System.Diagnostics;
using System.Security.Claims;

namespace WebApplicationRestaurant.Web.Middleware;

public sealed class TelemetryContextMiddleware(RequestDelegate next, ILogger<TelemetryContextMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext httpContext)
    {
        var path = httpContext.Request.Path;
        if (IsNonTelemetryPath(path))
        {
            await next(httpContext);
            return;
        }

        var activity = Activity.Current;
        var routeValues = httpContext.GetRouteData().Values;

        var area = routeValues.TryGetValue("area", out var areaObj) ? areaObj?.ToString() : null;
        var controller = routeValues.TryGetValue("controller", out var ctrlObj) ? ctrlObj?.ToString() : null;
        var action = routeValues.TryGetValue("action", out var actionObj) ? actionObj?.ToString() : null;

        if (!string.IsNullOrEmpty(area))
        {
            activity?.SetTag("mvc.area", area);
        }

        if (!string.IsNullOrEmpty(controller))
        {
            activity?.SetTag("mvc.controller", controller);
        }

        if (!string.IsNullOrEmpty(action))
        {
            activity?.SetTag("mvc.action", action);
        }

        var scopeValues = new Dictionary<string, object?>
        {
            ["RequestId"] = httpContext.TraceIdentifier
        };

        if (!string.IsNullOrEmpty(area))
        {
            scopeValues["Area"] = area;
        }

        if (!string.IsNullOrEmpty(controller))
        {
            scopeValues["Controller"] = controller;
        }

        if (!string.IsNullOrEmpty(action))
        {
            scopeValues["Action"] = action;
        }

        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            var userId = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var roles = string.Join(",", httpContext.User.FindAll(ClaimTypes.Role).Select(c => c.Value));

            if (!string.IsNullOrEmpty(userId))
            {
                activity?.SetTag("enduser.id", userId);
                scopeValues["UserId"] = userId;
            }

            if (!string.IsNullOrEmpty(roles))
            {
                activity?.SetTag("enduser.roles", roles);
                scopeValues["UserRoles"] = roles;
            }
        }

        using (logger.BeginScope(scopeValues))
        {
            await next(httpContext);
        }
    }

    private static bool IsNonTelemetryPath(PathString path) =>
        path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/lib", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/css", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/js", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase);
}

public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext httpContext)
    {
        ApplyHeaders(httpContext);

        httpContext.Response.OnStarting(() =>
        {
            ApplyAuthenticatedCacheHeaders(httpContext);
            return Task.CompletedTask;
        });

        return next(httpContext);
    }

    private static void ApplyHeaders(HttpContext httpContext)
    {
        var headers = httpContext.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "geolocation=(), microphone=(), camera=()";
        headers["Content-Security-Policy"] =
            "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

        ApplyAuthenticatedCacheHeaders(httpContext);
    }

    private static void ApplyAuthenticatedCacheHeaders(HttpContext httpContext)
    {
        if (httpContext.User.Identity?.IsAuthenticated == true && !IsStaticAssetPath(httpContext.Request.Path))
        {
            var headers = httpContext.Response.Headers;
            headers["Cache-Control"] = "no-store, no-cache";
            headers["Pragma"] = "no-cache";
        }
    }

    private static bool IsStaticAssetPath(PathString path) =>
        path.StartsWithSegments("/lib", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/css", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/js", StringComparison.OrdinalIgnoreCase) ||
        path.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase);
}
