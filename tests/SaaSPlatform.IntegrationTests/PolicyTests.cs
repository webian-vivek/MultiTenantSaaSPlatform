using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using SaaSPlatform.Api.Auth;
using SaaSPlatform.Core;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class PolicyTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();
    private HttpClient _owner = null!;
    private HttpClient _admin = null!;
    private HttpClient _member = null!;

    public async Task InitializeAsync()
    {
        _owner = await _factory.SignUpAndLoginAsync("Acme", "owner@acme.test");
        _admin = await _factory.AddUserAsync(_owner, "admin@acme.test", Roles.Admin);
        _member = await _factory.AddUserAsync(_owner, "member@acme.test", Roles.Member);
    }

    public async Task DisposeAsync()
    {
        _owner.Dispose();
        _admin.Dispose();
        _member.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Owners_and_admins_can_manage_users_but_members_cannot()
    {
        (await _owner.GetAsync("/api/users")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await _admin.GetAsync("/api/users")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await _member.GetAsync("/api/users")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await _member.GetAsync("/api/invitations")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Without_a_token_the_answer_is_401_not_403()
    {
        using var anonymous = _factory.CreateClient();

        (await anonymous.GetAsync(new Uri("/api/users", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Members_can_still_use_projects_and_see_their_plan()
    {
        (await _member.GetAsync("/api/projects")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await _member.GetAsync("/api/tenant")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(Roles.Owner, true)]
    [InlineData(Roles.Admin, false)]
    [InlineData(Roles.Member, false)]
    public async Task Only_the_owner_can_manage_billing(string role, bool allowed)
    {
        var authorization = _factory.Services.GetRequiredService<IAuthorizationService>();
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(JwtTokenService.RoleClaim, role)], "test", nameType: "sub", roleType: JwtTokenService.RoleClaim));

        var result = await authorization.AuthorizeAsync(user, Policies.CanManageBilling);

        result.Succeeded.ShouldBe(allowed);
    }
}
