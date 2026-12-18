using System.Net;
using System.Net.Http.Json;
using SaaSPlatform.Core;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

/// <summary>
/// Users are the one tenant-owned table without a query filter, so they are protected by explicit checks in
/// TenantUserService. These tests prove those checks work: an owner of tenant B can't see or change tenant A's people.
/// </summary>
public sealed class UserAndInvitationIsolationTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();
    private HttpClient _ownerA = null!;
    private HttpClient _ownerB = null!;
    private string _memberOfA = null!;
    private Guid _invitationOfA;

    public async Task InitializeAsync()
    {
        _ownerA = await _factory.SignUpAndLoginAsync("Tenant A", "owner@a.test");
        _ownerB = await _factory.SignUpAndLoginAsync("Tenant B", "owner@b.test");
        await _factory.UpgradeToProAsync("Tenant A"); // room for the extra users these tests add

        using var member = await _factory.AddUserAsync(_ownerA, "member@a.test", Roles.Member);
        _memberOfA = (await member.GetFromJsonAsync<MeDto>("/api/auth/me"))!.UserId;

        var invited = await _ownerA.PostAsJsonAsync("/api/invitations", new { email = "pending@a.test", role = "Member" });
        _invitationOfA = (await invited.Content.ReadFromJsonAsync<IdDto>())!.Id;
    }

    public async Task DisposeAsync()
    {
        _ownerA.Dispose();
        _ownerB.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Tenant_B_sees_only_its_own_users_and_invitations()
    {
        (await _ownerB.GetFromJsonAsync<List<UserDto>>("/api/users"))!.Select(u => u.Email).ShouldBe(["owner@b.test"]);
        (await _ownerB.GetFromJsonAsync<List<IdDto>>("/api/invitations"))!.ShouldBeEmpty();
    }

    [Fact]
    public async Task Tenant_B_cannot_change_or_remove_tenant_As_user()
    {
        (await _ownerB.PutAsJsonAsync($"/api/users/{_memberOfA}/role", new { role = "Owner" })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await _ownerB.DeleteAsync($"/api/users/{_memberOfA}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Still there, still a Member.
        var users = await _ownerA.GetFromJsonAsync<List<UserDto>>("/api/users");
        users!.Single(u => u.Id == _memberOfA).Role.ShouldBe("Member");
    }

    [Fact]
    public async Task Tenant_B_cannot_revoke_tenant_As_invitation()
    {
        (await _ownerB.DeleteAsync($"/api/invitations/{_invitationOfA}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        (await _ownerA.GetFromJsonAsync<List<IdDto>>("/api/invitations"))!.Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_invitation_always_joins_the_tenant_that_sent_it()
    {
        // Tenant B's owner is not involved at all: the code alone decides the tenant, and it came from tenant A.
        await _factory.AddUserAsync(_ownerA, "new@a.test", Roles.Admin);

        (await _ownerA.GetFromJsonAsync<List<UserDto>>("/api/users"))!.Select(u => u.Email).ShouldContain("new@a.test");
        (await _ownerB.GetFromJsonAsync<List<UserDto>>("/api/users"))!.Select(u => u.Email).ShouldNotContain("new@a.test");
    }

    private sealed record IdDto(Guid Id);

    private sealed record UserDto(string Id, string Email, string Role);

    private sealed record MeDto(string UserId);
}
