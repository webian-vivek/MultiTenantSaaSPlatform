using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Caching;
using SaaSPlatform.Infrastructure.Data;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class PlanCacheTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();
    private Guid _tenantId;

    public async Task InitializeAsync()
    {
        (await _factory.SignUpAsync("Acme", "owner@acme.test")).EnsureSuccessStatusCode();
        using var scope = _factory.Services.CreateScope();
        _tenantId = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Tenants.Select(t => t.Id).SingleAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    // Each call uses a fresh scope and DbContext, like a new request would.
    private async Task<Plan> GetAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<TenantPlanCache>().GetPlanAsync(_tenantId);
    }

    private async Task InvalidateAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<TenantPlanCache>().InvalidateAsync(_tenantId);
    }

    private async Task ChangePlanInDatabaseAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = await db.Tenants.SingleAsync();
        tenant.StartCheckout("sub_x");
        tenant.ActivatePro(DateTimeOffset.UtcNow.AddDays(30));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task The_second_lookup_is_served_from_the_cache()
    {
        (await GetAsync()).ShouldBe(Plan.Free);

        await ChangePlanInDatabaseAsync(); // changed behind the cache's back

        (await GetAsync()).ShouldBe(Plan.Free); // still the cached answer
    }

    [Fact]
    public async Task Invalidating_makes_the_next_lookup_read_the_new_plan()
    {
        await GetAsync();
        await ChangePlanInDatabaseAsync();

        await InvalidateAsync();

        (await GetAsync()).ShouldBe(Plan.Pro);
    }

    [Fact]
    public async Task If_the_cache_itself_fails_the_plan_is_read_from_the_database()
    {
        await ChangePlanInDatabaseAsync();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cache = new TenantPlanCache(new BrokenCache(), db, NullLogger<TenantPlanCache>.Instance);

        (await cache.GetPlanAsync(_tenantId)).ShouldBe(Plan.Pro);
        await Should.NotThrowAsync(() => cache.InvalidateAsync(_tenantId)); // a failing clear is logged, not thrown
    }

    private sealed class BrokenCache : HybridCache
    {
        public override ValueTask<T> GetOrCreateAsync<TState, T>(string key, TState state, Func<TState, CancellationToken, ValueTask<T>> factory, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Redis is down.");

        public override ValueTask SetAsync<T>(string key, T value, HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Redis is down.");

        public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Redis is down.");

        public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Redis is down.");
    }
}
