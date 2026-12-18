using SaaSPlatform.Core.Usage;
using StackExchange.Redis;

namespace SaaSPlatform.Infrastructure.Usage;

/// <summary>
/// One Redis hash per day, "usage:2026-12-18", with a field per tenant. HINCRBY is atomic, so many API instances
/// can count at once without losing calls. The hash expires after 3 days, by which time the hourly job has saved it to SQL Server.
/// </summary>
public sealed class RedisUsageCounter(IConnectionMultiplexer redis) : IUsageCounter
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(3);

    private static string Key(DateOnly day) => $"usage:{day:yyyy-MM-dd}";

    private static string Field(Guid tenantId) => tenantId.ToString("N");

    public async Task IncrementAsync(Guid tenantId, DateOnly day, CancellationToken cancellationToken = default)
    {
        var db = redis.GetDatabase();
        var key = Key(day);

        await db.HashIncrementAsync(key, Field(tenantId));

        // Set the expiry only if the key has none yet, so the first call of the day starts the 3-day clock.
        await db.KeyExpireAsync(key, KeepFor, ExpireWhen.HasNoExpiry);
    }

    public async Task<long> GetAsync(Guid tenantId, DateOnly day, CancellationToken cancellationToken = default)
    {
        var value = await redis.GetDatabase().HashGetAsync(Key(day), Field(tenantId));
        return value.HasValue ? (long)value : 0;
    }

    public async Task<IReadOnlyDictionary<Guid, long>> GetDayAsync(DateOnly day, CancellationToken cancellationToken = default)
    {
        var entries = await redis.GetDatabase().HashGetAllAsync(Key(day));
        return entries.ToDictionary(e => Guid.ParseExact(e.Name.ToString(), "N"), e => (long)e.Value);
    }
}
