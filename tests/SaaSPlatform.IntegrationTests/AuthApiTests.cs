using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using SaaSPlatform.Infrastructure.Data;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class AuthApiTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Signup_creates_the_tenant_on_the_free_plan()
    {
        var response = await _factory.SignUpAsync("Acme Ltd.", "owner@acme.test");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await response.Content.ReadFromJsonAsync<SignupDto>();
        body!.OrganisationName.ShouldBe("Acme Ltd.");
        body.Slug.ShouldBe("acme-ltd");
        body.Plan.ShouldBe("Free");
    }

    [Fact]
    public async Task The_owner_can_log_in_and_the_token_carries_the_tenant_and_role()
    {
        var signup = await (await _factory.SignUpAsync("Acme", "owner@acme.test")).Content.ReadFromJsonAsync<SignupDto>();
        using var client = await _factory.CreateClientForAsync("owner@acme.test");

        var me = await client.GetFromJsonAsync<MeDto>("/api/auth/me");

        me!.Email.ShouldBe("owner@acme.test");
        me.TenantId.ShouldBe(signup!.TenantId.ToString());
        me.Roles.ShouldBe(["Owner"]);
    }

    [Fact]
    public async Task Two_organisations_get_different_tenant_ids()
    {
        await _factory.SignUpAsync("Acme", "owner@acme.test");
        await _factory.SignUpAsync("Globex", "owner@globex.test");
        using var acme = await _factory.CreateClientForAsync("owner@acme.test");
        using var globex = await _factory.CreateClientForAsync("owner@globex.test");

        var acmeTenant = (await acme.GetFromJsonAsync<MeDto>("/api/auth/me"))!.TenantId;
        var globexTenant = (await globex.GetFromJsonAsync<MeDto>("/api/auth/me"))!.TenantId;

        acmeTenant.ShouldNotBe(globexTenant);
    }

    [Fact]
    public async Task The_same_organisation_name_twice_returns_409()
    {
        await _factory.SignUpAsync("Acme Ltd", "first@acme.test");

        // Different spelling, same slug ("acme-ltd"), so it counts as the same name.
        var response = await _factory.SignUpAsync("ACME ltd.", "second@acme.test");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task An_email_that_is_already_registered_returns_409()
    {
        await _factory.SignUpAsync("Acme", "owner@acme.test");

        var response = await _factory.SignUpAsync("Globex", "owner@acme.test");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task A_weak_password_returns_400_and_saves_nothing()
    {
        var response = await _factory.SignUpAsync("Acme", "owner@acme.test", password: "weak");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // The tenant row was written inside the transaction before Identity rejected the password.
        // The rollback must have removed it, so no orphan tenant is left without an owner.
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Tenants.Count().ShouldBe(0);

        // And the name is still free to use.
        (await _factory.SignUpAsync("Acme", "owner@acme.test")).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_wrong_password_returns_401()
    {
        await _factory.SignUpAsync("Acme", "owner@acme.test");
        using var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = "owner@acme.test", password = "Wrong_Passw0rd!" });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        await _factory.SignUpAsync("Acme", "owner@acme.test");
        using var client = _factory.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            await client.PostAsJsonAsync("/api/auth/login", new { email = "owner@acme.test", password = "Wrong_Passw0rd!" });
        }

        // Even the right password is refused while the account is locked.
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = "owner@acme.test", password = ApiFactory.Password });
        response.StatusCode.ShouldBe(HttpStatusCode.Locked);
    }

    [Fact]
    public async Task Me_without_a_token_returns_401()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync(new Uri("/api/auth/me", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private sealed record SignupDto(Guid TenantId, string OrganisationName, string Slug, string Plan);

    private sealed record MeDto(string UserId, string Email, string TenantId, string[] Roles);
}
