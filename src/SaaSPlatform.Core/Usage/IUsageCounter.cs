namespace SaaSPlatform.Core.Usage;

/// <summary>
/// Counts API calls per tenant per day. The real one uses Redis, because a counter that is bumped on every request
/// has to be very cheap. Without Redis (tests, or running without the container) an in-memory one is used.
/// </summary>
public interface IUsageCounter
{
    Task IncrementAsync(Guid tenantId, DateOnly day, CancellationToken cancellationToken = default);

    Task<long> GetAsync(Guid tenantId, DateOnly day, CancellationToken cancellationToken = default);

    /// <summary>Every tenant's count for one day, for the hourly job that saves them to SQL Server.</summary>
    Task<IReadOnlyDictionary<Guid, long>> GetDayAsync(DateOnly day, CancellationToken cancellationToken = default);
}
