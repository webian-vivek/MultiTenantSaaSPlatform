using Microsoft.EntityFrameworkCore;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Caching;
using SaaSPlatform.Infrastructure.Data;

namespace SaaSPlatform.Infrastructure.Tenants;

/// <summary>Reads how much of its plan the current tenant has used. The plan itself comes from the cache.</summary>
public class PlanService(AppDbContext db, ITenantProvider tenantProvider, TenantPlanCache planCache, TimeProvider clock)
{
    public async Task<TenantUsage> GetUsageAsync(CancellationToken ct = default)
    {
        var tenantId = tenantProvider.TenantId ?? throw new InvalidOperationException("There is no current tenant.");
        var now = clock.GetUtcNow();

        var plan = await planCache.GetPlanAsync(tenantId, ct);

        // AppUser has no query filter (login must find users before a tenant is known), so the tenant is named here.
        var users = await db.Users.CountAsync(u => u.TenantId == tenantId, ct);
        var projects = await db.Projects.CountAsync(ct);

        // Expiry is checked in memory because SQLite (used by the tests) can't compare a DateTimeOffset column in SQL.
        var open = await db.Invitations.Where(i => i.AcceptedAt == null).ToListAsync(ct);
        var pending = open.Count(i => i.IsPending(now));

        return new TenantUsage(plan, users, pending, projects);
    }
}
