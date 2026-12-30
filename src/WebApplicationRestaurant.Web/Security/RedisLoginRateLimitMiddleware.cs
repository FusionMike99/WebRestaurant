using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.RateLimiting;
using StackExchange.Redis;
using WebApplicationRestaurant.Application.Observability;

namespace WebApplicationRestaurant.Web.Security;

public sealed class RedisLoginRateLimitMiddleware(
    RequestDelegate next,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<RedisLoginRateLimitMiddleware> logger)
{
    private const string SlidingWindowScript = """
        local key = KEYS[1]
        local now = tonumber(ARGV[1])
        local windowMs = tonumber(ARGV[2])
        local member = ARGV[3]
        local limit = tonumber(ARGV[4])
        redis.call('ZREMRANGEBYSCORE', key, '-inf', now - windowMs)
        local current = redis.call('ZCARD', key)
        if current >= limit then
            redis.call('PEXPIRE', key, windowMs)
            return 0
        end
        redis.call('ZADD', key, now, member)
        redis.call('PEXPIRE', key, windowMs)
        return 1
        """;

    public async Task InvokeAsync(HttpContext httpContext)
    {
        var endpoint = httpContext.GetEndpoint();
        var rateLimitAttr = endpoint?.Metadata.GetMetadata<EnableRateLimitingAttribute>();
        if (rateLimitAttr is null || !string.Equals(rateLimitAttr.PolicyName, "login", StringComparison.Ordinal))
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
        var windowMs = windowSeconds * 1000L;
        var nowMs = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var instanceName = configuration["Cache:InstanceName"];
        if (string.IsNullOrWhiteSpace(instanceName))
        {
            instanceName = "WebRestaurant:";
        }

        var clientIp = ResolveClientIp(httpContext);
        var key = (RedisKey)$"{instanceName}ratelimit:login:{clientIp}";
        var member = (RedisValue)$"{nowMs}:{Guid.NewGuid():N}";

        try
        {
            var db = redis.GetDatabase();
            var result = await db.ScriptEvaluateAsync(
                SlidingWindowScript,
                [key],
                [nowMs, windowMs, member, permitLimit]);

            if ((long)result == 0)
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
