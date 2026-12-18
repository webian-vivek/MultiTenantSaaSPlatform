using System.Net;
using System.Net.Http.Json;
using SaaSPlatform.Core;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class PlanLimitTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();
    private HttpClient _owner = null!;

    public async Task InitializeAsync() => _owner = await _factory.SignUpAndLoginAsync("Acme", "owner@acme.test");

    public async Task DisposeAsync()
    {
        _owner.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task A_new_tenant_is_on_the_free_plan_with_its_limits_shown()
    {
        var tenant = await _owner.GetFromJsonAsync<TenantDto>("/api/tenant");

        tenant!.Plan.ShouldBe("Free");
        tenant.Users.ShouldBe(new UsageDto(1, 3));
        tenant.Projects.ShouldBe(new UsageDto(0, 5));
    }

    [Fact]
    public async Task Free_allows_5_projects_and_the_sixth_returns_409()
    {
        for (var i = 1; i <= 5; i++)
        {
            (await _owner.PostAsJsonAsync("/api/projects", new { name = $"Project {i}" })).StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        (await _owner.PostAsJsonAsync("/api/projects", new { name = "One too many" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Deleting_a_project_makes_room_again()
    {
        var ids = new List<Guid>();
        for (var i = 1; i <= 5; i++)
        {
            var created = await _owner.PostAsJsonAsync("/api/projects", new { name = $"Project {i}" });
            ids.Add((await created.Content.ReadFromJsonAsync<IdDto>())!.Id);
        }

        await _owner.DeleteAsync($"/api/projects/{ids[0]}");

        (await _owner.PostAsJsonAsync("/api/projects", new { name = "Fits now" })).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Pro_has_no_project_limit()
    {
        await _factory.UpgradeToProAsync("Acme");

        for (var i = 1; i <= 7; i++)
        {
            (await _owner.PostAsJsonAsync("/api/projects", new { name = $"Project {i}" })).StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        (await _owner.GetFromJsonAsync<TenantDto>("/api/tenant"))!.Projects.ShouldBe(new UsageDto(7, null));
    }

    [Fact]
    public async Task Free_allows_3_users_and_pending_invitations_use_up_seats()
    {
        // The owner is seat 1. Two invitations fill seats 2 and 3, before anyone has accepted.
        (await _owner.PostAsJsonAsync("/api/invitations", new { email = "a@acme.test", role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await _owner.PostAsJsonAsync("/api/invitations", new { email = "b@acme.test", role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.Created);

        (await _owner.PostAsJsonAsync("/api/invitations", new { email = "c@acme.test", role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await _owner.GetFromJsonAsync<TenantDto>("/api/tenant"))!.Users.ShouldBe(new UsageDto(3, 3));
    }

    [Fact]
    public async Task Accepting_does_not_use_an_extra_seat_and_revoking_frees_one()
    {
        using var ravi = await _factory.AddUserAsync(_owner, "ravi@acme.test", Roles.Member);
        var invited = await (await _owner.PostAsJsonAsync("/api/invitations", new { email = "b@acme.test", role = "Member" }))
            .Content.ReadFromJsonAsync<IdDto>();

        (await _owner.GetFromJsonAsync<TenantDto>("/api/tenant"))!.Users.Used.ShouldBe(3);
        (await _owner.PostAsJsonAsync("/api/invitations", new { email = "c@acme.test", role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await _owner.DeleteAsync($"/api/invitations/{invited!.Id}");

        (await _owner.PostAsJsonAsync("/api/invitations", new { email = "c@acme.test", role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task An_expired_invitation_no_longer_holds_a_seat()
    {
        await _owner.PostAsJsonAsync("/api/invitations", new { email = "a@acme.test", role = "Member" });
        await _owner.PostAsJsonAsync("/api/invitations", new { email = "b@acme.test", role = "Member" });

        _factory.Clock.Advance(TimeSpan.FromDays(8));

        // Only the app's clock moved. Login tokens are checked against the real clock, so the owner stays logged in.
        (await _owner.PostAsJsonAsync("/api/invitations", new { email = "c@acme.test", role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Pro_allows_more_users()
    {
        await _factory.UpgradeToProAsync("Acme");

        for (var i = 1; i <= 5; i++)
        {
            (await _owner.PostAsJsonAsync("/api/invitations", new { email = $"user{i}@acme.test", role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.Created);
        }
    }

    [Fact]
    public async Task One_tenants_usage_does_not_count_against_another()
    {
        for (var i = 1; i <= 5; i++)
        {
            await _owner.PostAsJsonAsync("/api/projects", new { name = $"Project {i}" });
        }

        using var other = await _factory.SignUpAndLoginAsync("Globex", "owner@globex.test");

        (await other.PostAsJsonAsync("/api/projects", new { name = "Globex project" })).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await other.GetFromJsonAsync<TenantDto>("/api/tenant"))!.Projects.ShouldBe(new UsageDto(1, 5));
    }

    private sealed record IdDto(Guid Id);

    private sealed record UsageDto(int Used, int? Limit);

    private sealed record TenantDto(string Plan, UsageDto Users, UsageDto Projects);
}
