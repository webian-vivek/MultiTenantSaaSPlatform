using Microsoft.Extensions.Logging;

namespace SaaSPlatform.Infrastructure.Jobs;

/// <summary>Used when Hangfire is switched off (tests, small setups): sends right away, and only logs a failure.</summary>
public class InlineExpiryNotifier(ExpiryEmailJob job, ILogger<InlineExpiryNotifier> logger) : IExpiryNotifier
{
    public async Task NotifyExpiredAsync(Guid tenantId, DateTimeOffset expiredAt, CancellationToken ct = default)
    {
        try
        {
            await job.SendAsync(tenantId, expiredAt, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The plan-expired email for tenant {TenantId} could not be sent.", tenantId);
        }
    }
}
