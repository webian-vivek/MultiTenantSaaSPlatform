namespace SaaSPlatform.Core.Usage;

/// <summary>
/// How many API calls a tenant made on one day (UTC). The live count is in Redis while the day runs,
/// and an hourly job copies it here, so the history survives Redis being flushed.
/// Not an ITenantEntity on purpose: the job that writes it runs with no current tenant,
/// so the usage service names the tenant itself in every query.
/// </summary>
public class TenantDailyUsage
{
    public Guid TenantId { get; set; }

    public DateOnly Day { get; set; }

    public long Calls { get; set; }
}
