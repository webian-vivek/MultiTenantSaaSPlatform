using System.Net;
using System.Net.Http.Json;
using SaaSPlatform.Core;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class UserManagementTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();
    private HttpClient _owner = null!;
    private HttpClient _admin = null!;
    private string _ownerId = null!;
    private string _adminId = null!;

    public async Task InitializeAsync()
    {
        _owner = await _factory.SignUpAndLoginAsync("Acme", "owner@acme.test");
        _admin = await _factory.AddUserAsync(_owner, "admin@acme.test", Roles.Admin);
        _ownerId = (await _owner.GetFromJsonAsync<MeDto>("/api/auth/me"))!.UserId;
        _adminId = (await _admin.GetFromJsonAsync<MeDto>("/api/auth/me"))!.UserId;
    }

    public async Task DisposeAsync()
    {
        _owner.Dispose();
        _admin.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task The_list_shows_the_tenants_users_with_their_roles()
    {
        var users = await _owner.GetFromJsonAsync<List<UserDto>>("/api/users");

        users!.Select(u => (u.Email, u.Role)).ShouldBe([("admin@acme.test", "Admin"), ("owner@acme.test", "Owner")]);
    }

    [Fact]
    public async Task An_owner_can_change_a_role_and_the_next_login_shows_it()
    {
        (await _owner.PutAsJsonAsync($"/api/users/{_adminId}/role", new { role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var again = await _factory.CreateClientForAsync("admin@acme.test");
        (await again.GetFromJsonAsync<MeDto>("/api/auth/me"))!.Roles.ShouldBe(["Member"]);
    }

    [Fact]
    public async Task An_admin_cannot_make_an_owner_or_touch_one()
    {
        (await _admin.PutAsJsonAsync($"/api/users/{_adminId}/role", new { role = "Owner" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await _admin.PutAsJsonAsync($"/api/users/{_ownerId}/role", new { role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await _admin.DeleteAsync($"/api/users/{_ownerId}")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task The_last_owner_cannot_be_demoted_or_removed()
    {
        (await _owner.PutAsJsonAsync($"/api/users/{_ownerId}/role", new { role = "Admin" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await _owner.DeleteAsync($"/api/users/{_ownerId}")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task With_a_second_owner_the_first_can_step_down()
    {
        await _owner.PutAsJsonAsync($"/api/users/{_adminId}/role", new { role = "Owner" });

        (await _owner.PutAsJsonAsync($"/api/users/{_ownerId}/role", new { role = "Admin" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task An_unknown_role_returns_400()
    {
        (await _owner.PutAsJsonAsync($"/api/users/{_adminId}/role", new { role = "Wizard" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_removed_user_can_no_longer_log_in_and_frees_a_seat()
    {
        (await _owner.DeleteAsync($"/api/users/{_adminId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var client = _factory.CreateClient();
        (await client.PostAsJsonAsync("/api/auth/login", new { email = "admin@acme.test", password = ApiFactory.Password }))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await _owner.GetFromJsonAsync<TenantDto>("/api/tenant"))!.Users.Used.ShouldBe(1);
    }

    private sealed record UserDto(string Id, string Email, string Role);

    private sealed record MeDto(string UserId, string[] Roles);

    private sealed record TenantDto(UsageDto Users);

    private sealed record UsageDto(int Used, int? Limit);
}
