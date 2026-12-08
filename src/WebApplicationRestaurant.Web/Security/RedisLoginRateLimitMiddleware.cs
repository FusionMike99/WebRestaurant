using System.Globalization;
using System.Net;
using StackExchange.Redis;
using WebApplicationRestaurant.Application.Observability;

namespace WebApplicationRestaurant.Web.Security;

public sealed class RedisLoginRateLimitMiddleware(
    RequestDelegate next,
    IConfiguration configuration,
    ILogger<RedisLoginRateLimitMiddleware> logger)
{
    private const string IncrementScript = """
        local current = redis.call('INCR', KEYS[1])
        if current == 1 then
            redis.call('EXPIRE', KEYS[1], tonumber(ARGV[1]))
        end
        return current
        """;

    private static readonly PathString LoginPath = new("/Account/Login");

    public async Task InvokeAsync(HttpContext httpContext)
    {
        if (!HttpMethods.IsPost(httpContext.Request.Method) ||
            !httpContext.Request.Path.Equals(LoginPath, StringComparison.OrdinalIgnoreCase))
        {
            await next(httpContext);
            return;
        }

        var redis = httpContext.RequestServices.GetService<IConnectionMultiplexer>();
        if (redis is null || !redis.IsConnected)
        {
            await next(httpContext);
            return;
        }

        var permitLimit = Math.Max(1, configuration.GetValue("RateLimiting:LoginPermitLimit", 15));
        var windowSeconds = Math.Max(1, configuration.GetValue("RateLimiting:LoginWindowSeconds", 60));
        var clientIp = ResolveClientIp(httpContext);
        var windowBucket = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / windowSeconds;
        var key = (RedisKey)$"ratelimit:login:{clientIp}:{windowBucket}";

        try
        {
            var db = redis.GetDatabase();
            var result = await db.ScriptEvaluateAsync(
                IncrementScript,
                [key],
                [(RedisValue)(windowSeconds + 5)]);

            var count = (long)result;
            if (count > permitLimit)
            {
                logger.LoginRateLimited("redis");
                RestaurantTelemetry.AuthLogins.Add(1, new KeyValuePair<string, object?>("outcome", "rate_limited"));
                httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                httpContext.Response.Headers.RetryAfter = windowSeconds.ToString(CultureInfo.InvariantCulture);
                return;
            }
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            // Fall back cleanly to the in-process SlidingWindowRateLimiter when Redis is transiently unavailable.
            logger.LogWarning(ex, "Redis login rate-limit check failed; falling back to local rate limiter.");
        }

        await next(httpContext);
    }

    private static string ResolveClientIp(HttpContext httpContext)
    {
        var ip = httpContext.Connection.RemoteIpAddress;
        if (ip is null)
        {
            return "unknown";
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        return ip.Equals(IPAddress.IPv6Loopback) ? IPAddress.Loopback.ToString() : ip.ToString();
    }
}
