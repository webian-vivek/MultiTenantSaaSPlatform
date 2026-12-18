using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Jobs;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class ExpiryJobTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();
    private HttpClient _acme = null!;

    public async Task InitializeAsync() => _acme = await _factory.SignUpAndLoginAsync("Acme", "owner@acme.test");

    public async Task DisposeAsync()
    {
        _acme.Dispose();
        await _factory.DisposeAsync();
    }

    private async Task<int> RunJobAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ExpireSubscriptionsJob>().RunAsync();
    }

    private async Task<Plan> PlanOfAsync(string name)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Tenants.Where(t => t.Name == name).Select(t => t.Plan).SingleAsync();
    }

    [Fact]
    public async Task A_tenant_that_stayed_unpaid_past_the_grace_period_goes_back_to_free_and_the_owner_is_emailed()
    {
        await _factory.UpgradeToProAsync("Acme", paidFor: TimeSpan.FromDays(30));
        _factory.Clock.Advance(TimeSpan.FromDays(30) + Tenant.ExpiryGrace + TimeSpan.FromHours(1));

        (await RunJobAsync()).ShouldBe(1);

        (await PlanOfAsync("Acme")).ShouldBe(Plan.Free);
        var email = _factory.Emails.Sent.Single();
        email.Recipient.ShouldBe("owner@acme.test");
        email.Subject.ShouldContain("Pro plan");
    }

    [Fact]
    public async Task A_tenant_inside_the_grace_period_stays_on_pro_and_gets_no_email()
    {
        await _factory.UpgradeToProAsync("Acme", paidFor: TimeSpan.FromDays(30));
        _factory.Clock.Advance(TimeSpan.FromDays(31));

        (await RunJobAsync()).ShouldBe(0);

        (await PlanOfAsync("Acme")).ShouldBe(Plan.Pro);
        _factory.Emails.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task Running_the_job_twice_downgrades_and_emails_once()
    {
        await _factory.UpgradeToProAsync("Acme", paidFor: TimeSpan.FromDays(1));
        _factory.Clock.Advance(TimeSpan.FromDays(10));

        (await RunJobAsync()).ShouldBe(1);
        (await RunJobAsync()).ShouldBe(0);

        _factory.Emails.Sent.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Only_the_overdue_tenant_is_touched()
    {
        using var other = await _factory.SignUpAndLoginAsync("Globex", "owner@globex.test");
        await _factory.UpgradeToProAsync("Acme", paidFor: TimeSpan.FromDays(1));
        await _factory.UpgradeToProAsync("Globex", paidFor: TimeSpan.FromDays(60));
        _factory.Clock.Advance(TimeSpan.FromDays(10));

        await RunJobAsync();

        (await PlanOfAsync("Acme")).ShouldBe(Plan.Free);
        (await PlanOfAsync("Globex")).ShouldBe(Plan.Pro);
        _factory.Emails.Sent.Single().Recipient.ShouldBe("owner@acme.test");
    }

    [Fact]
    public async Task A_failing_email_does_not_stop_the_downgrade()
    {
        await _factory.UpgradeToProAsync("Acme", paidFor: TimeSpan.FromDays(1));
        _factory.Clock.Advance(TimeSpan.FromDays(10));
        _factory.Emails.Fail = true;

        (await RunJobAsync()).ShouldBe(1);

        (await PlanOfAsync("Acme")).ShouldBe(Plan.Free);
    }

    [Fact]
    public async Task A_late_payment_after_the_downgrade_brings_pro_back()
    {
        await _factory.UpgradeToProAsync("Acme", paidFor: TimeSpan.FromDays(1));
        _factory.Clock.Advance(TimeSpan.FromDays(10));
        await RunJobAsync();

        string subscriptionId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            subscriptionId = (await db.Tenants.SingleAsync()).RazorpaySubscriptionId!;
        }

        var json = JsonSerializer.Serialize(new
        {
            entity = "event",
            @event = "subscription.charged",
            payload = new { subscription = new { entity = new { id = subscriptionId, current_end = _factory.Clock.GetUtcNow().AddDays(30).ToUnixTimeSeconds() } } },
        });
        (await _factory.PostWebhookAsync(json, "evt_late")).EnsureSuccessStatusCode();

        (await PlanOfAsync("Acme")).ShouldBe(Plan.Pro);
    }

    [Fact]
    public async Task The_downgrade_shows_up_in_the_api_even_after_the_plan_was_cached()
    {
        await _factory.UpgradeToProAsync("Acme", paidFor: TimeSpan.FromDays(1));

        // Fill the plan cache: the plan limit check reads the plan through it.
        await _acme.PostAsJsonAsync("/api/projects", new { name = "One" });

        _factory.Clock.Advance(TimeSpan.FromDays(10));
        await RunJobAsync();

        // Pro allows unlimited projects, Free allows 5. If the old cached "Pro" were still served, the 6th would succeed.
        for (var i = 2; i <= 5; i++)
        {
            (await _acme.PostAsJsonAsync("/api/projects", new { name = $"P{i}" })).EnsureSuccessStatusCode();
        }

        (await _acme.PostAsJsonAsync("/api/projects", new { name = "P6" })).StatusCode.ShouldBe(System.Net.HttpStatusCode.Conflict);
    }

    // ---- the email job on its own ----

    [Fact]
    public async Task The_email_job_emails_every_owner()
    {
        await _factory.AddUserAsync(_acme, "admin@acme.test", "Admin");
        _factory.Emails.Fail = false;
        var before = _factory.Emails.Sent.Count;

        using var scope = _factory.Services.CreateScope();
        var tenantId = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Tenants.Select(t => t.Id).SingleAsync();
        await scope.ServiceProvider.GetRequiredService<ExpiryEmailJob>().SendAsync(tenantId, DateTimeOffset.UtcNow);

        var sent = _factory.Emails.Sent.Skip(before).ToList();
        sent.Count.ShouldBe(1); // the Owner, not the Admin
        sent[0].Recipient.ShouldBe("owner@acme.test");
    }

    [Fact]
    public async Task The_email_job_throws_when_sending_fails_so_hangfire_retries_it()
    {
        _factory.Emails.Fail = true;

        using var scope = _factory.Services.CreateScope();
        var tenantId = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Tenants.Select(t => t.Id).SingleAsync();

        await Should.ThrowAsync<HttpRequestException>(() =>
            scope.ServiceProvider.GetRequiredService<ExpiryEmailJob>().SendAsync(tenantId, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task The_email_job_uses_the_same_idempotency_key_on_every_retry()
    {
        using var scope = _factory.Services.CreateScope();
        var tenantId = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Tenants.Select(t => t.Id).SingleAsync();
        var job = scope.ServiceProvider.GetRequiredService<ExpiryEmailJob>();
        var expiredAt = DateTimeOffset.UtcNow;

        await job.SendAsync(tenantId, expiredAt);
        await job.SendAsync(tenantId, expiredAt);

        _factory.Emails.Sent.Select(e => e.IdempotencyKey).Distinct().Count().ShouldBe(1);
    }
}
