using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Caching;
using SaaSPlatform.Infrastructure.Data;

namespace SaaSPlatform.Infrastructure.Jobs;

/// <summary>
/// Runs once a day. A paid plan normally renews through the Razorpay webhook. If the webhook never came (a missed event,
/// a card that kept failing), the tenant would stay on Pro forever. This job is the safety net: Pro tenants whose paid-until
/// date passed more than the grace period ago go back to Free.
/// </summary>
public class ExpireSubscriptionsJob(
    AppDbContext db,
    TenantPlanCache planCache,
    IExpiryNotifier notifier,
    TimeProvider clock,
    ILogger<ExpireSubscriptionsJob> logger)
{
    public async Task<int> RunAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();

        // The date test is done in memory on purpose: it is a small list (only Pro tenants), and the rule itself
        // lives in Tenant.ExpireIfOverdue, so there is one place that decides.
        var proTenants = await db.Tenants.Where(t => t.Plan == Plan.Pro && t.PlanExpiresAt != null).ToListAsync(ct);

        var expired = new List<(Guid Id, DateTimeOffset ExpiredAt)>();
        foreach (var tenant in proTenants)
        {
            var paidUntil = tenant.PlanExpiresAt!.Value;
            if (tenant.ExpireIfOverdue(now))
            {
                expired.Add((tenant.Id, paidUntil));
            }
        }

        if (expired.Count == 0)
        {
            return 0;
        }

        await db.SaveChangesAsync(ct);

        foreach (var (id, expiredAt) in expired)
        {
            await planCache.InvalidateAsync(id, ct);
            try
            {
                await notifier.NotifyExpiredAsync(id, expiredAt, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The downgrade is already saved. A failed email must not undo it or hide the other tenants.
                logger.LogWarning(ex, "Could not queue the plan-expired email for tenant {TenantId}.", id);
            }

            logger.LogInformation("Tenant {TenantId} was moved to Free because its Pro plan ended on {ExpiredAt}.", id, expiredAt);
        }

        return expired.Count;
    }
}
