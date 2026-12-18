using SaaSPlatform.Core.Usage;
using SaaSPlatform.Infrastructure.Usage;

namespace SaaSPlatform.IntegrationTests;

/// <summary>Wraps the in-memory counter so a test can make it fail, like Redis being down.</summary>
public sealed class SwitchableUsageCounter(InMemoryUsageCounter inner) : IUsageCounter
{
    public bool Fail { get; set; }

    public void Clear() => inner.Clear();

    public Task IncrementAsync(Guid tenantId, DateOnly day, CancellationToken cancellationToken = default) =>
        Fail ? throw new InvalidOperationException("Redis is down.") : inner.IncrementAsync(tenantId, day, cancellationToken);

    public Task<long> GetAsync(Guid tenantId, DateOnly day, CancellationToken cancellationToken = default) =>
        Fail ? throw new InvalidOperationException("Redis is down.") : inner.GetAsync(tenantId, day, cancellationToken);

    public Task<IReadOnlyDictionary<Guid, long>> GetDayAsync(DateOnly day, CancellationToken cancellationToken = default) =>
        Fail ? throw new InvalidOperationException("Redis is down.") : inner.GetDayAsync(day, cancellationToken);
}
