using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Data;

namespace SaaSPlatform.Infrastructure.Caching;

/// <summary>
/// A tenant's plan is read on almost every request (limits, rate limiting) and changes rarely, so it is cached.
/// HybridCache keeps a copy in memory (fast, per instance) and, when Redis is configured, a shared copy in Redis.
/// Whoever changes a plan must call <see cref="InvalidateAsync"/>: the billing webhook and the daily expiry job do.
/// If the cache itself fails (Redis down), the plan is simply read from SQL Server, so a cache problem never breaks a request.
/// </summary>
public class TenantPlanCache(HybridCache cache, AppDbContext db, ILogger<TenantPlanCache> logger)
{
    // The shared copy can live 10 minutes. Each instance's in-memory copy lives only 1 minute, because clearing the cache on
    // one instance can't clear the in-memory copies on the others: a plan change reaches them within a minute at worst.
    private static readonly HybridCacheEntryOptions Options = new()
    {
        Expiration = TimeSpan.FromMinutes(10),
        LocalCacheExpiration = TimeSpan.FromMinutes(1),
    };

    private static string Key(Guid tenantId) => $"plan:{tenantId:N}";

    public async Task<Plan> GetPlanAsync(Guid tenantId, CancellationToken ct = default)
    {
        try
        {
            return await cache.GetOrCreateAsync(Key(tenantId), async token => await LoadAsync(tenantId, token), Options, cancellationToken: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The plan cache failed. Reading the plan from the database instead.");
            return await LoadAsync(tenantId, ct);
        }
    }

    public async Task InvalidateAsync(Guid tenantId, CancellationToken ct = default)
    {
        try
        {
            await cache.RemoveAsync(Key(tenantId), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The entry will expire by itself within minutes.
            logger.LogWarning(ex, "Could not clear a tenant's cached plan. It will expire on its own.");
        }
    }

    private Task<Plan> LoadAsync(Guid tenantId, CancellationToken ct) =>
        db.Tenants.Where(t => t.Id == tenantId).Select(t => t.Plan).SingleAsync(ct);
}
