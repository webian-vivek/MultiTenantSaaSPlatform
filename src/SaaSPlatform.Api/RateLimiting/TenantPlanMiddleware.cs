using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Caching;

namespace SaaSPlatform.Api.RateLimiting;

/// <summary>
/// Looks up the caller's plan (from the cache) and leaves it on the request, because the rate limiter's partition
/// function is not async and can't call the cache itself. If the lookup fails the caller gets the Free limit.
/// </summary>
public class TenantPlanMiddleware(RequestDelegate next, ILogger<TenantPlanMiddleware> logger)
{
    public const string ItemKey = "tenant-plan";

    public async Task InvokeAsync(HttpContext context, ITenantProvider tenant, TenantPlanCache plans)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (tenant.TenantId is { } tenantId)
        {
            try
            {
                context.Items[ItemKey] = await plans.GetPlanAsync(tenantId, context.RequestAborted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not read the plan of tenant {TenantId}. Using the Free limit.", tenantId);
                context.Items[ItemKey] = Plan.Free;
            }
        }

        await next(context);
    }
}
