using System.Collections.Concurrent;
using SaaSPlatform.Core.Usage;

namespace SaaSPlatform.Infrastructure.Usage;

/// <summary>Used when no Redis is configured. Counts live only as long as the process, which is fine for tests and quick local runs.</summary>
public sealed class InMemoryUsageCounter : IUsageCounter
{
    private readonly ConcurrentDictionary<(Guid TenantId, DateOnly Day), long> _counts = new();

    public Task IncrementAsync(Guid tenantId, DateOnly day, CancellationToken cancellationToken = default)
    {
        _counts.AddOrUpdate((tenantId, day), 1, (_, current) => current + 1);
        return Task.CompletedTask;
    }

    public Task<long> GetAsync(Guid tenantId, DateOnly day, CancellationToken cancellationToken = default) =>
        Task.FromResult(_counts.GetValueOrDefault((tenantId, day)));

    public Task<IReadOnlyDictionary<Guid, long>> GetDayAsync(DateOnly day, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, long>>(
            _counts.Where(c => c.Key.Day == day).ToDictionary(c => c.Key.TenantId, c => c.Value));

    /// <summary>Forgets everything, like Redis being restarted. Used by tests.</summary>
    public void Clear() => _counts.Clear();
}
