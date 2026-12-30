using System.Diagnostics;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using WebApplicationRestaurant.Web.Middleware;

namespace WebApplicationRestaurant.UnitTests.Web;

public sealed class WebMiddlewareTests
{
    [Test]
    public async Task SecurityHeadersMiddleware_SetsAllSecurityHeadersAndInvokesNext()
    {
        var nextCalled = false;
        var middleware = new SecurityHeadersMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext();

        await middleware.InvokeAsync(context);

        using (Assert.Multiple())
        {
            await Assert.That(nextCalled).IsTrue();
            await Assert.That(context.Response.Headers["X-Content-Type-Options"].ToString()).IsEqualTo("nosniff");
            await Assert.That(context.Response.Headers["X-Frame-Options"].ToString()).IsEqualTo("DENY");
            await Assert.That(context.Response.Headers["Referrer-Policy"].ToString()).IsEqualTo("strict-origin-when-cross-origin");
            await Assert.That(context.Response.Headers["Permissions-Policy"].ToString())
                .IsEqualTo("geolocation=(), microphone=(), camera=()");
            await Assert.That(context.Response.Headers["Content-Security-Policy"].ToString())
                .Contains("frame-ancestors 'none'")
                .And.Contains("style-src 'self'")
                .And.DoesNotContain("'unsafe-inline'");
            await Assert.That(context.Response.Headers.ContainsKey("Cache-Control")).IsFalse();
        }
    }

    [Test]
    public async Task SecurityHeadersMiddleware_AuthenticatedNonStaticResponse_SetsNoStoreCacheControl()
    {
        var middleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask);
        var context = new DefaultHttpContext
        {
            Request = { Path = "/Waiter/Ordering" },
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "u1")], "TestAuth"))
        };

        await middleware.InvokeAsync(context);

        using (Assert.Multiple())
        {
            await Assert.That(context.Response.Headers["Cache-Control"].ToString()).IsEqualTo("no-store, no-cache");
            await Assert.That(context.Response.Headers["Pragma"].ToString()).IsEqualTo("no-cache");
        }
    }

    [Test]
    public async Task SecurityHeadersMiddleware_AuthenticatedStaticAsset_DoesNotSetNoStoreCacheControl()
    {
        var middleware = new SecurityHeadersMiddleware(_ => Task.CompletedTask);
        var context = new DefaultHttpContext
        {
            Request = { Path = "/css/site.css" },
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "u1")], "TestAuth"))
        };

        await middleware.InvokeAsync(context);

        await Assert.That(context.Response.Headers.ContainsKey("Cache-Control")).IsFalse();
    }

    [Test]
    public async Task TelemetryContextMiddleware_AuthenticatedRequestWithRoute_SetsPiiFreeActivityTagsAndLogScope()
    {
        var logger = new ScopeCapturingLogger<TelemetryContextMiddleware>();
        var nextCalled = false;
        var middleware = new TelemetryContextMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, logger);

        var context = new DefaultHttpContext
        {
            TraceIdentifier = "trace-123",
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "user-42"),
                new Claim(ClaimTypes.Name, "secret_login"),
                new Claim(ClaimTypes.Email, "secret@restaurant.local"),
                new Claim(ClaimTypes.Role, "waiter"),
                new Claim(ClaimTypes.Role, "cooker")
            ], "TestAuth"))
        };
        context.Features.Set<IRoutingFeature>(new RoutingFeature
        {
            RouteData = new RouteData(new RouteValueDictionary
            {
                ["area"] = "Waiter",
                ["controller"] = "Ordering",
                ["action"] = "Create"
            })
        });

        using var activity = new Activity("TestRequest").Start();
        await middleware.InvokeAsync(context);

        var scope = logger.LastScope;
        await Assert.That(scope).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(nextCalled).IsTrue();
            await Assert.That(activity.GetTagItem("mvc.area")).IsEqualTo("Waiter");
            await Assert.That(activity.GetTagItem("mvc.controller")).IsEqualTo("Ordering");
            await Assert.That(activity.GetTagItem("mvc.action")).IsEqualTo("Create");
            await Assert.That(activity.GetTagItem("enduser.id")).IsEqualTo("user-42");
            await Assert.That(activity.GetTagItem("enduser.roles")).IsEqualTo("waiter,cooker");
            await Assert.That(activity.TagObjects.Any(t => t.Value?.ToString()?.Contains("secret", StringComparison.OrdinalIgnoreCase) == true)).IsFalse();

            await Assert.That(scope!["RequestId"]).IsEqualTo("trace-123");
            await Assert.That(scope["Area"]).IsEqualTo("Waiter");
            await Assert.That(scope["Controller"]).IsEqualTo("Ordering");
            await Assert.That(scope["Action"]).IsEqualTo("Create");
            await Assert.That(scope["UserId"]).IsEqualTo("user-42");
            await Assert.That(scope["UserRoles"]).IsEqualTo("waiter,cooker");
            await Assert.That(scope.Values.Any(v => v?.ToString()?.Contains("secret", StringComparison.OrdinalIgnoreCase) == true)).IsFalse();
        }
    }

    [Test]
    public async Task TelemetryContextMiddleware_AnonymousRequestWithoutRoute_InvokesNextWithOnlyRequestIdScope()
    {
        var logger = new ScopeCapturingLogger<TelemetryContextMiddleware>();
        var nextCalled = false;
        var middleware = new TelemetryContextMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, logger);

        var context = new DefaultHttpContext { TraceIdentifier = "anon-trace-99" };

        await middleware.InvokeAsync(context);

        var scope = logger.LastScope;
        await Assert.That(scope).IsNotNull();
        using (Assert.Multiple())
        {
            await Assert.That(nextCalled).IsTrue();
            await Assert.That(scope!.Count).IsEqualTo(1);
            await Assert.That(scope["RequestId"]).IsEqualTo("anon-trace-99");
        }
    }

    [Test]
    public async Task TelemetryContextMiddleware_HealthAndStaticPaths_SkipScopeAllocation()
    {
        var logger = new ScopeCapturingLogger<TelemetryContextMiddleware>();
        var middleware = new TelemetryContextMiddleware(_ => Task.CompletedTask, logger);

        var healthContext = new DefaultHttpContext { Request = { Path = "/health/live" } };
        var staticContext = new DefaultHttpContext { Request = { Path = "/lib/bootstrap/dist/css/bootstrap.min.css" } };

        await middleware.InvokeAsync(healthContext);
        await middleware.InvokeAsync(staticContext);

        await Assert.That(logger.LastScope).IsNull();
    }

    private sealed class ScopeCapturingLogger<T> : ILogger<T>
    {
        public Dictionary<string, object?>? LastScope { get; private set; }

        public IDisposable BeginScope<TState>(TState state) where TState : notnull
        {
            if (state is Dictionary<string, object?> dict)
            {
                LastScope = new Dictionary<string, object?>(dict);
            }

            return NullScope.Instance;
        }

        public bool IsEnabled(LogLevel logLevel) => false;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();
            public void Dispose() { }
        }
    }

    [Test]
    [Arguments("/Account/Login")]
    [Arguments("/Account/Login/")]
    [Arguments("/Account/Login/1")]
    public async Task RedisLoginRateLimitMiddleware_WithLoginMetadata_InvokesNextWhenRedisNotConfigured(string path)
    {
        var nextCalled = false;
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        var logger = new ScopeCapturingLogger<WebApplicationRestaurant.Web.Security.RedisLoginRateLimitMiddleware>();
        var middleware = new WebApplicationRestaurant.Web.Security.RedisLoginRateLimitMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            config,
            TimeProvider.System,
            logger);

        var context = new DefaultHttpContext
        {
            Request = { Path = path, Method = HttpMethods.Post },
            RequestServices = new EmptyServiceProvider()
        };
        context.SetEndpoint(new Endpoint(
            _ => Task.CompletedTask,
            new EndpointMetadataCollection(new Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute("login")),
            "login"));

        await middleware.InvokeAsync(context);

        await Assert.That(nextCalled).IsTrue();
    }

    [Test]
    public async Task RedisLoginRateLimitMiddleware_WithoutLoginMetadata_BypassesEvenWithTrailingPath()
    {
        var nextCalled = false;
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        var logger = new ScopeCapturingLogger<WebApplicationRestaurant.Web.Security.RedisLoginRateLimitMiddleware>();
        var middleware = new WebApplicationRestaurant.Web.Security.RedisLoginRateLimitMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            config,
            TimeProvider.System,
            logger);

        var context = new DefaultHttpContext
        {
            Request = { Path = "/Account/Login", Method = HttpMethods.Get },
            RequestServices = new EmptyServiceProvider()
        };

        await middleware.InvokeAsync(context);

        await Assert.That(nextCalled).IsTrue();
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}
