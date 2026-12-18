using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Jobs;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class UsageTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();
    private HttpClient _acme = null!;

    public async Task InitializeAsync() => _acme = await _factory.SignUpAndLoginAsync("Acme", "owner@acme.test");

    public async Task DisposeAsync()
    {
        _acme.Dispose();
        await _factory.DisposeAsync();
    }

    private static async Task<List<UsageDto>> UsageAsync(HttpClient client, int days = 7) =>
        (await client.GetFromJsonAsync<List<UsageDto>>($"/api/usage?days={days}"))!;

    private async Task FlushAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<FlushUsageJob>().RunAsync();
    }

    [Fact]
    public async Task Every_call_of_the_logged_in_tenant_is_counted_per_day()
    {
        _factory.UsageCounter.Clear();
        await _acme.GetAsync("/api/projects");
        await _acme.GetAsync("/api/projects");

        // Two project calls plus this usage call itself.
        (await UsageAsync(_acme))[0].Calls.ShouldBe(3);
    }

    [Fact]
    public async Task Tenants_are_counted_separately()
    {
        using var globex = await _factory.SignUpAndLoginAsync("Globex", "owner@globex.test");
        _factory.UsageCounter.Clear();
        await globex.GetAsync("/api/projects");
        await globex.GetAsync("/api/projects");
        await globex.GetAsync("/api/projects");

        (await UsageAsync(_acme))[0].Calls.ShouldBe(1);
        (await UsageAsync(globex))[0].Calls.ShouldBe(4);
    }

    [Fact]
    public async Task Calls_without_a_token_are_not_counted()
    {
        _factory.UsageCounter.Clear();
        using var anonymous = _factory.CreateClient();
        await anonymous.GetAsync("/health/live");
        await anonymous.GetAsync("/api/projects"); // 401

        (await UsageAsync(_acme))[0].Calls.ShouldBe(1);
    }

    [Fact]
    public async Task A_broken_counter_does_not_break_requests()
    {
        _factory.UsageCounter.Fail = true;

        (await _acme.GetAsync("/api/projects")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await _acme.PostAsJsonAsync("/api/projects", new { name = "Still works" })).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task The_response_has_one_entry_per_day_with_zeros_for_quiet_days()
    {
        var usage = await UsageAsync(_acme, days: 7);

        usage.Count.ShouldBe(7);
        usage.Select(u => u.Day).Distinct().Count().ShouldBe(7);
        usage.Skip(1).ShouldAllBe(u => u.Calls == 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(91)]
    public async Task Days_outside_1_to_90_are_rejected(int days)
    {
        (await _acme.GetAsync($"/api/usage?days={days}")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Members_cannot_read_usage()
    {
        using var member = await _factory.AddUserAsync(_acme, "member@acme.test", "Member");

        (await member.GetAsync("/api/usage")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_usage_endpoint_needs_a_token()
    {
        using var anonymous = _factory.CreateClient();

        (await anonymous.GetAsync("/api/usage")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // ---- the hourly flush to SQL ----

    [Fact]
    public async Task The_flush_job_saves_the_counts_to_the_database()
    {
        _factory.UsageCounter.Clear();
        await _acme.GetAsync("/api/projects");
        await _acme.GetAsync("/api/projects");

        await FlushAsync();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.TenantDailyUsage.SingleAsync()).Calls.ShouldBe(2);
    }

    [Fact]
    public async Task Flushing_twice_gives_the_same_numbers_and_never_double_counts()
    {
        _factory.UsageCounter.Clear();
        await _acme.GetAsync("/api/projects");

        await FlushAsync();
        await FlushAsync();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.TenantDailyUsage.SingleAsync()).Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Losing_the_live_counter_never_lowers_saved_history()
    {
        _factory.UsageCounter.Clear();
        await _acme.GetAsync("/api/projects");
        await _acme.GetAsync("/api/projects");
        await FlushAsync();

        _factory.UsageCounter.Clear(); // Redis restarted and lost its data
        await _acme.GetAsync("/api/projects");
        await FlushAsync();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.TenantDailyUsage.SingleAsync()).Calls.ShouldBe(2);
    }

    [Fact]
    public async Task Usage_is_read_back_from_the_database_after_the_live_counter_is_gone()
    {
        _factory.UsageCounter.Clear();
        await _acme.GetAsync("/api/projects");
        await FlushAsync();
        _factory.UsageCounter.Clear();

        // The saved 1 is still there. The live counter only adds this usage call, and the larger number wins.
        (await UsageAsync(_acme))[0].Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Yesterdays_calls_are_saved_after_midnight_and_appear_in_the_history()
    {
        _factory.UsageCounter.Clear();
        await _acme.GetAsync("/api/projects");
        await _acme.GetAsync("/api/projects");

        _factory.Clock.Advance(TimeSpan.FromHours(24));
        await FlushAsync();
        _factory.UsageCounter.Clear();

        var usage = await UsageAsync(_acme);
        usage[1].Calls.ShouldBe(2); // yesterday
        usage[0].Calls.ShouldBe(1); // today: only the usage call just made
    }

    private sealed record UsageDto(DateOnly Day, long Calls);
}
