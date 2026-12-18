using SaaSPlatform.Infrastructure.Usage;

namespace SaaSPlatform.Infrastructure.Jobs;

/// <summary>Runs every hour: saves the live call counters to SQL Server.</summary>
public class FlushUsageJob(UsageService usage)
{
    public Task RunAsync(CancellationToken ct = default) => usage.FlushAsync(ct);
}
