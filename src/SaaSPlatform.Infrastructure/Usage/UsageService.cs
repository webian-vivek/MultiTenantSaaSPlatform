using Microsoft.EntityFrameworkCore;
using SaaSPlatform.Core.Usage;
using SaaSPlatform.Infrastructure.Data;

namespace SaaSPlatform.Infrastructure.Usage;

public sealed record DailyUsage(DateOnly Day, long Calls);

/// <summary>Saves the live counters to SQL Server, and reads a tenant's recent usage back.</summary>
public class UsageService(AppDbContext db, IUsageCounter counter, TimeProvider clock)
{
    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    /// <summary>
    /// Copies yesterday's and today's counts from the live counter into SQL Server. Yesterday is included because the last
    /// hour of a day is only saved after midnight.
    /// It writes absolute totals, never "add 1", and never lowers a saved number. So running it twice, retrying it after a
    /// failure, or Redis losing its data can't make the history wrong.
    /// </summary>
    public async Task FlushAsync(CancellationToken ct = default)
    {
        foreach (var day in new[] { Today.AddDays(-1), Today })
        {
            var live = await counter.GetDayAsync(day, ct);
            if (live.Count == 0)
            {
                continue;
            }

            // Only tenants that exist, so a stray id in Redis can't break the whole save.
            var liveIds = live.Keys.ToList();
            var known = await db.Tenants.Where(t => liveIds.Contains(t.Id)).Select(t => t.Id).ToListAsync(ct);
            var saved = await db.TenantDailyUsage.Where(u => u.Day == day).ToDictionaryAsync(u => u.TenantId, ct);

            foreach (var tenantId in known)
            {
                var calls = live[tenantId];
                if (saved.TryGetValue(tenantId, out var row))
                {
                    row.Calls = Math.Max(row.Calls, calls);
                }
                else
                {
                    db.TenantDailyUsage.Add(new TenantDailyUsage { TenantId = tenantId, Day = day, Calls = calls });
                }
            }

            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// The last <paramref name="days"/> days for one tenant, newest first, with zeros for quiet days.
    /// Today and yesterday also look at the live counter, because the hourly job may not have saved their latest calls yet.
    /// </summary>
    public async Task<IReadOnlyList<DailyUsage>> GetRecentAsync(Guid tenantId, int days, CancellationToken ct = default)
    {
        var today = Today;
        var first = today.AddDays(-(days - 1));

        // TenantDailyUsage has no query filter (the flush job has no tenant), so the tenant is named here.
        var saved = await db.TenantDailyUsage
            .Where(u => u.TenantId == tenantId && u.Day >= first)
            .ToDictionaryAsync(u => u.Day, u => u.Calls, ct);

        var result = new List<DailyUsage>();
        for (var i = 0; i < days; i++)
        {
            var day = today.AddDays(-i);
            var calls = saved.GetValueOrDefault(day);
            if (i <= 1)
            {
                calls = Math.Max(calls, await counter.GetAsync(tenantId, day, ct));
            }

            result.Add(new DailyUsage(day, calls));
        }

        return result;
    }
}
