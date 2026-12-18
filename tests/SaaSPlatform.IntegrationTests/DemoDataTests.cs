using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Demo;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class DemoDataTests : IAsyncLifetime
{
    // Switch the demo data on, and make the platform admin the same address the seeder creates.
    private readonly ApiFactory _factory = new(("DemoData:Enabled", "true"), ("Platform:AdminEmails:0", DemoDataSeeder.PlatformAdminEmail));

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private Task<HttpClient> LoginAsync(string email) => _factory.CreateClientForAsync(email, DemoDataSeeder.DefaultPassword);

    [Fact]
    public async Task The_demo_owner_admin_and_member_can_log_in_with_their_roles()
    {
        foreach (var (email, role) in new[] { (DemoDataSeeder.OwnerEmail, "Owner"), (DemoDataSeeder.AdminEmail, "Admin"), (DemoDataSeeder.MemberEmail, "Member") })
        {
            using var client = await LoginAsync(email);
            var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
            me.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe([role]);
        }
    }

    [Fact]
    public async Task The_demo_organisation_has_sample_projects_and_tasks()
    {
        using var owner = await LoginAsync(DemoDataSeeder.OwnerEmail);

        var projects = await owner.GetFromJsonAsync<JsonElement>("/api/projects");

        projects.EnumerateArray().Select(p => p.GetProperty("name").GetString()).ShouldBe(["Website", "Mobile app"], ignoreOrder: true);
        var website = projects.EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Website").GetProperty("id").GetGuid();
        (await owner.GetFromJsonAsync<JsonElement>($"/api/projects/{website}/tasks")).GetArrayLength().ShouldBe(3);
    }

    [Fact]
    public async Task The_second_demo_organisation_cannot_see_the_first_ones_data()
    {
        using var globex = await LoginAsync(DemoDataSeeder.OtherOwnerEmail);

        var projects = await globex.GetFromJsonAsync<JsonElement>("/api/projects");

        projects.EnumerateArray().Select(p => p.GetProperty("name").GetString()).ShouldBe(["Secret plans"]);
    }

    [Fact]
    public async Task The_demo_platform_admin_can_use_the_admin_endpoints_and_the_demo_owner_cannot()
    {
        using var platform = await LoginAsync(DemoDataSeeder.PlatformAdminEmail);
        using var owner = await LoginAsync(DemoDataSeeder.OwnerEmail);

        var tenants = await platform.GetFromJsonAsync<JsonElement>("/api/admin/tenants");

        tenants.GetProperty("total").GetInt32().ShouldBe(3);
        (await owner.GetAsync("/api/admin/tenants")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Seeding_twice_changes_nothing()
    {
        await DemoDataSeeder.SeedAsync(_factory.Services);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Tenants.CountAsync()).ShouldBe(3);
        (await db.Users.CountAsync()).ShouldBe(5);
        (await db.Projects.IgnoreQueryFilters().CountAsync()).ShouldBe(3);
    }

    [Fact]
    public async Task A_removed_demo_user_comes_back_when_seeding_runs_again()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Users.Remove(await db.Users.SingleAsync(u => u.Email == DemoDataSeeder.MemberEmail));
            await db.SaveChangesAsync();
        }

        await DemoDataSeeder.SeedAsync(_factory.Services);

        using var member = await LoginAsync(DemoDataSeeder.MemberEmail);
        (await member.GetAsync("/api/projects")).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var again = _factory.Services.CreateScope();
        (await again.ServiceProvider.GetRequiredService<AppDbContext>().Projects.IgnoreQueryFilters().CountAsync()).ShouldBe(3); // projects not duplicated
    }

    [Fact]
    public async Task Nothing_is_seeded_unless_the_setting_is_on()
    {
        await using var plain = new ApiFactory();
        using var client = plain.CreateClient(); // starts the app

        using var scope = plain.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Tenants.CountAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task Nothing_is_seeded_in_production_even_if_the_setting_is_on()
    {
        await using var production = new ApiFactory(("DemoData:Enabled", "true")) { EnvironmentName = "Production" };
        using var client = production.CreateClient(); // starts the app

        using var scope = production.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Tenants.CountAsync()).ShouldBe(0);
    }
}
