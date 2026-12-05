using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace WebApplicationRestaurant.Infrastructure.Observability;

public sealed class DistributedCacheHealthCheck(IDistributedCache cache) : IHealthCheck
{
    private const string HealthKey = "__webrestaurant_health__";

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await cache.GetAsync(HealthKey, cancellationToken);
            return HealthCheckResult.Healthy("Distributed cache is reachable.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Distributed cache is unreachable.", ex);
        }
    }
}
