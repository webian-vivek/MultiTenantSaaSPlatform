using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class AdminTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();
    private HttpClient _admin = null!;
    private HttpClient _acme = null!;

    public async Task InitializeAsync()
    {
        _admin = await _factory.SignUpAndLoginAsync("Platform HQ", ApiFactory.AdminEmail);
        _acme = await _factory.SignUpAndLoginAsync("Acme", "owner@acme.test");
        await _factory.UpgradeToProAsync("Acme");
    }

    public async Task DisposeAsync()
    {
        _admin.Dispose();
        _acme.Dispose();
        await _factory.DisposeAsync();
    }

    [Theory]
    [InlineData("/api/admin/tenants")]
    [InlineData("/api/admin/billing-events")]
    public async Task A_tenant_owner_cannot_use_the_admin_endpoints(string url)
    {
        // Acme's Owner has the highest role inside their tenant, which gives no platform access.
        (await _acme.GetAsync(url)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_admin_endpoints_need_a_token()
    {
        using var anonymous = _factory.CreateClient();

        (await anonymous.GetAsync("/api/admin/tenants")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_admin_sees_every_tenant_with_plan_and_counts()
    {
        await _acme.PostAsJsonAsync("/api/projects", new { name = "One" });
        await _acme.PostAsJsonAsync("/api/projects", new { name = "Two" });
        await _factory.AddUserAsync(_acme, "member@acme.test", "Member");

        var page = (await _admin.GetFromJsonAsync<JsonElement>("/api/admin/tenants"))!;

        page.GetProperty("total").GetInt32().ShouldBe(2);
        var items = page.GetProperty("items").EnumerateArray().ToList();
        var acme = items.Single(t => t.GetProperty("name").GetString() == "Acme");
        acme.GetProperty("plan").GetString().ShouldBe("Pro");
        acme.GetProperty("users").GetInt32().ShouldBe(2);
        acme.GetProperty("projects").GetInt32().ShouldBe(2); // counted although the admin belongs to another tenant
        var hq = items.Single(t => t.GetProperty("name").GetString() == "Platform HQ");
        hq.GetProperty("plan").GetString().ShouldBe("Free");
        hq.GetProperty("projects").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task Paging_returns_the_requested_slice_and_the_total()
    {
        var page = (await _admin.GetFromJsonAsync<JsonElement>("/api/admin/tenants?skip=1&take=1"))!;

        page.GetProperty("total").GetInt32().ShouldBe(2);
        page.GetProperty("items").GetArrayLength().ShouldBe(1);
        page.GetProperty("items")[0].GetProperty("name").GetString().ShouldBe("Platform HQ"); // sorted by name: Acme, Platform HQ
    }

    [Theory]
    [InlineData("skip=-1")]
    [InlineData("take=0")]
    [InlineData("take=201")]
    public async Task Bad_paging_values_are_rejected(string query)
    {
        (await _admin.GetAsync($"/api/admin/tenants?{query}")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task One_tenant_can_be_read_with_its_last_7_days_of_usage()
    {
        var page = (await _admin.GetFromJsonAsync<JsonElement>("/api/admin/tenants"))!;
        var acmeId = page.GetProperty("items").EnumerateArray().Single(t => t.GetProperty("name").GetString() == "Acme").GetProperty("id").GetGuid();

        var detail = (await _admin.GetFromJsonAsync<JsonElement>($"/api/admin/tenants/{acmeId}"))!;

        detail.GetProperty("tenant").GetProperty("name").GetString().ShouldBe("Acme");
        detail.GetProperty("usage").GetArrayLength().ShouldBe(7);
    }

    [Fact]
    public async Task An_unknown_tenant_is_404()
    {
        (await _admin.GetAsync($"/api/admin/tenants/{Guid.NewGuid()}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Billing_events_are_listed_newest_first()
    {
        var subscription = await StartCheckoutAsync();
        await _factory.PostWebhookAsync(Event("subscription.activated", subscription), "evt_1");
        _factory.Clock.Advance(TimeSpan.FromMinutes(5));
        await _factory.PostWebhookAsync(Event("subscription.charged", subscription), "evt_2");

        var events = (await _admin.GetFromJsonAsync<JsonElement>("/api/admin/billing-events"))!.EnumerateArray().ToList();

        events.Select(e => e.GetProperty("eventId").GetString()).ShouldBe(["evt_2", "evt_1"]);
        events[0].GetProperty("eventName").GetString().ShouldBe("subscription.charged");
    }

    [Fact]
    public async Task The_admin_email_matches_whatever_the_upper_and_lower_case()
    {
        await using var factory = new ApiFactory();
        using var admin = await factory.SignUpAndLoginAsync("Shout", "Platform@Owner.Test");

        (await admin.GetAsync("/api/admin/tenants")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    private async Task<string> StartCheckoutAsync()
    {
        using var owner = await _factory.SignUpAndLoginAsync("Beta", "owner@beta.test");
        var response = await owner.PostAsync("/api/billing/checkout", content: null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("subscriptionId").GetString()!;
    }

    private static string Event(string name, string subscriptionId) =>
        JsonSerializer.Serialize(new
        {
            entity = "event",
            @event = name,
            payload = new { subscription = new { entity = new { id = subscriptionId, current_end = 1768694400 } } },
        });
}
