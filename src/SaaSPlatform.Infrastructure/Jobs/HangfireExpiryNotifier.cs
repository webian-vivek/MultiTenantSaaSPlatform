using Hangfire;

namespace SaaSPlatform.Infrastructure.Jobs;

/// <summary>Puts the email in the Hangfire queue. Hangfire retries it if sending fails.</summary>
public class HangfireExpiryNotifier(IBackgroundJobClient jobs) : IExpiryNotifier
{
    public Task NotifyExpiredAsync(Guid tenantId, DateTimeOffset expiredAt, CancellationToken ct = default)
    {
        jobs.Enqueue<ExpiryEmailJob>(job => job.SendAsync(tenantId, expiredAt, CancellationToken.None));
        return Task.CompletedTask;
    }
}
