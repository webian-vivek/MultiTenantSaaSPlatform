using Hangfire;

namespace SaaSPlatform.Infrastructure.Jobs;

public static class RecurringJobs
{
    /// <summary>Registers the schedules. Hangfire stores them in SQL Server, and registering again just updates them.</summary>
    public static void Register(IRecurringJobManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);

        // 02:00 UTC every day.
        manager.AddOrUpdate<ExpireSubscriptionsJob>("expire-subscriptions", job => job.RunAsync(CancellationToken.None), "0 2 * * *");
        manager.AddOrUpdate<FlushUsageJob>("flush-usage", job => job.RunAsync(CancellationToken.None), Cron.Hourly());
    }
}
