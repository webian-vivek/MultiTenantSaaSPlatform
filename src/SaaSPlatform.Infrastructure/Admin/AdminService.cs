using Microsoft.EntityFrameworkCore;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Usage;

namespace SaaSPlatform.Infrastructure.Admin;

public sealed record TenantSummary(
    Guid Id,
    string Name,
    string Slug,
    string Plan,
    DateTimeOffset? PlanExpiresAt,
    DateTimeOffset CreatedAt,
    int Users,
    int Projects,
    long CallsLast7Days);

public sealed record TenantDetail(TenantSummary Tenant, IReadOnlyList<DailyUsage> Usage);

public sealed record TenantPage(int Total, IReadOnlyList<TenantSummary> Items);

public sealed record BillingEventSummary(string EventId, string EventName, DateTimeOffset ProcessedAt);

/// <summary>
/// What the platform owner sees: every tenant, not only their own.
/// This is the one service that deliberately looks across tenants, so it names what it reads
/// and the only <c>IgnoreQueryFilters()</c> in it (projects) is explained where it is used.
/// </summary>
public class AdminService(AppDbContext db, UsageService usage, TimeProvider clock)
{
    public const int MaxPageSize = 200;

    public async Task<TenantPage> ListTenantsAsync(int skip, int take, CancellationToken ct = default)
    {
        var total = await db.Tenants.CountAsync(ct);
        var tenants = await db.Tenants
            .OrderBy(t => t.Name).ThenBy(t => t.Id)
            .Skip(skip).Take(take)
            .ToListAsync(ct);

        return new TenantPage(total, await SummariesAsync(tenants, ct));
    }

    public async Task<TenantDetail?> GetTenantAsync(Guid tenantId, CancellationToken ct = default)
    {
        var tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Id == tenantId, ct);
        if (tenant is null)
        {
            return null;
        }

        var summary = (await SummariesAsync([tenant], ct)).Single();
        return new TenantDetail(summary, await usage.GetRecentAsync(tenantId, 7, ct));
    }

    /// <summary>The most recent webhook events from Razorpay, newest first. The table has no tenant column, so they are not per tenant.</summary>
    public async Task<IReadOnlyList<BillingEventSummary>> RecentBillingEventsAsync(int take, CancellationToken ct = default) =>
        await db.ProcessedWebhookEvents
            .OrderByDescending(e => e.ProcessedAt)
            .Take(take)
            .Select(e => new BillingEventSummary(e.Id, e.EventName, e.ProcessedAt))
            .ToListAsync(ct);

    private async Task<List<TenantSummary>> SummariesAsync(List<Tenant> tenants, CancellationToken ct)
    {
        var ids = tenants.Select(t => t.Id).ToList();
        var firstDay = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(-6);

        var users = await db.Users.Where(u => ids.Contains(u.TenantId))
            .GroupBy(u => u.TenantId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        // Projects have a query filter that shows only the caller's tenant. The platform owner needs every tenant's count,
        // so the filter is switched off for this one query, and the ids above limit it to the tenants on this page.
        var projects = await db.Projects.IgnoreQueryFilters().Where(p => ids.Contains(p.TenantId))
            .GroupBy(p => p.TenantId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        // Saved totals only (the live counter is saved every hour), so this can be up to an hour behind.
        var calls = (await db.TenantDailyUsage.Where(u => ids.Contains(u.TenantId) && u.Day >= firstDay)
                .Select(u => new { u.TenantId, u.Calls }).ToListAsync(ct))
            .GroupBy(u => u.TenantId).ToDictionary(g => g.Key, g => g.Sum(u => u.Calls));

        return tenants.Select(t => new TenantSummary(
            t.Id, t.Name, t.Slug, t.Plan.ToString(), t.PlanExpiresAt, t.CreatedAt,
            users.GetValueOrDefault(t.Id), projects.GetValueOrDefault(t.Id), calls.GetValueOrDefault(t.Id))).ToList();
    }
}
