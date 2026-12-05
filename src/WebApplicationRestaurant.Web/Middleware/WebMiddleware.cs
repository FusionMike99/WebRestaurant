using System.Diagnostics;
using System.Security.Claims;

namespace WebApplicationRestaurant.Web.Middleware;

public sealed class TelemetryContextMiddleware(RequestDelegate next, ILogger<TelemetryContextMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext httpContext)
    {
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
}

public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext httpContext)
    {
        httpContext.Response.OnStarting(() =>
        {
            ApplyHeaders(httpContext.Response.Headers);
            return Task.CompletedTask;
        });

        ApplyHeaders(httpContext.Response.Headers);
        return next(httpContext);
    }

    private static void ApplyHeaders(IHeaderDictionary headers)
    {
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "geolocation=(), microphone=(), camera=()";
        headers["Content-Security-Policy"] =
            "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    }
}
