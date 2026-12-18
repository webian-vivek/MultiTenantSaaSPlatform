using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Core.Usage;

namespace SaaSPlatform.Api.Usage;

/// <summary>
/// Counts one call for the logged-in tenant, per day. Requests without a token (sign-up, login, webhook, health checks) are not counted.
/// Counting must never break a request: if Redis is down, the call still goes through and a warning is logged.
/// </summary>
public class UsageCountingMiddleware(RequestDelegate next, ILogger<UsageCountingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, ITenantProvider tenant, IUsageCounter counter, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (tenant.TenantId is { } tenantId)
        {
            try
            {
                var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                await counter.IncrementAsync(tenantId, today, context.RequestAborted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not count an API call for tenant {TenantId}.", tenantId);
            }
        }

        await next(context);
    }
}
