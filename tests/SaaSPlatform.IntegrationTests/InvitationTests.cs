using System.Net;
using System.Net.Http.Json;
using SaaSPlatform.Core;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class InvitationTests : IAsyncLifetime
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
    public async Task An_invited_person_gets_an_email_and_can_join_the_tenant_with_the_chosen_role()
    {
        var response = await _owner.PostAsJsonAsync("/api/invitations", new { email = "Ravi@Acme.test", role = "Admin" });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.Content.ReadFromJsonAsync<InvitedDto>())!.EmailSent.ShouldBeTrue();
        var email = _factory.Emails.Sent.Single();
        email.Recipient.ShouldBe("ravi@acme.test"); // stored in lower case
        email.Body.ShouldContain("Invitation code: ");

        var ravi = await Accept(FakeNotificationSender.TokenIn(email), ApiFactory.Password);
        ravi.StatusCode.ShouldBe(HttpStatusCode.Created);

        using var client = await _factory.CreateClientForAsync("ravi@acme.test");
        var me = await client.GetFromJsonAsync<MeDto>("/api/auth/me");
        me!.Roles.ShouldBe(["Admin"]);
        var owner = await _owner.GetFromJsonAsync<MeDto>("/api/auth/me");
        me.TenantId.ShouldBe(owner!.TenantId); // joined the inviter's tenant
    }

    [Fact]
    public async Task The_code_works_only_once()
    {
        await _owner.PostAsJsonAsync("/api/invitations", new { email = "ravi@acme.test", role = "Member" });
        var code = FakeNotificationSender.TokenIn(_factory.Emails.Sent.Single());

        (await Accept(code, ApiFactory.Password)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await Accept(code, ApiFactory.Password)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_made_up_code_is_rejected()
    {
        (await Accept("not-a-real-code", ApiFactory.Password)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_code_stops_working_after_7_days()
    {
        await _owner.PostAsJsonAsync("/api/invitations", new { email = "ravi@acme.test", role = "Member" });
        var code = FakeNotificationSender.TokenIn(_factory.Emails.Sent.Single());

        _factory.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));

        (await Accept(code, ApiFactory.Password)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_weak_password_is_refused_and_the_invitation_can_still_be_used()
    {
        await _owner.PostAsJsonAsync("/api/invitations", new { email = "ravi@acme.test", role = "Member" });
        var code = FakeNotificationSender.TokenIn(_factory.Emails.Sent.Single());

        (await Accept(code, "weak")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await Accept(code, ApiFactory.Password)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_revoked_invitation_cannot_be_accepted()
    {
        var invited = await (await _owner.PostAsJsonAsync("/api/invitations", new { email = "ravi@acme.test", role = "Member" }))
            .Content.ReadFromJsonAsync<InvitedDto>();
        var code = FakeNotificationSender.TokenIn(_factory.Emails.Sent.Single());

        (await _owner.DeleteAsync($"/api/invitations/{invited!.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await Accept(code, ApiFactory.Password)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await _owner.GetFromJsonAsync<List<InvitedDto>>("/api/invitations"))!.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_invitation_is_kept_when_the_email_cannot_be_sent()
    {
        _factory.Emails.Fail = true;

        var response = await _owner.PostAsJsonAsync("/api/invitations", new { email = "ravi@acme.test", role = "Member" });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.Content.ReadFromJsonAsync<InvitedDto>())!.EmailSent.ShouldBeFalse();
        (await _owner.GetFromJsonAsync<List<InvitedDto>>("/api/invitations"))!.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Inviting_an_email_that_is_already_registered_or_already_invited_returns_409()
    {
        await _owner.PostAsJsonAsync("/api/invitations", new { email = "ravi@acme.test", role = "Member" });

        (await _owner.PostAsJsonAsync("/api/invitations", new { email = "RAVI@acme.test", role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await _owner.PostAsJsonAsync("/api/invitations", new { email = "owner@acme.test", role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Registered in another tenant counts too, because the email is the login name.
        await _factory.SignUpAsync("Globex", "priya@globex.test");
        (await _owner.PostAsJsonAsync("/api/invitations", new { email = "priya@globex.test", role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task An_unknown_role_returns_400()
    {
        (await _owner.PostAsJsonAsync("/api/invitations", new { email = "ravi@acme.test", role = "Wizard" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Only_an_owner_can_invite_another_owner()
    {
        await _factory.UpgradeToProAsync("Acme"); // the Free plan's 3 seats would run out before the last invitation
        using var admin = await _factory.AddUserAsync(_owner, "admin@acme.test", Roles.Admin);

        (await admin.PostAsJsonAsync("/api/invitations", new { email = "boss@acme.test", role = "Owner" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await admin.PostAsJsonAsync("/api/invitations", new { email = "new@acme.test", role = "Member" })).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await _owner.PostAsJsonAsync("/api/invitations", new { email = "boss@acme.test", role = "Owner" })).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    private async Task<HttpResponseMessage> Accept(string token, string password)
    {
        using var anonymous = _factory.CreateClient();
        return await anonymous.PostAsJsonAsync("/api/auth/accept-invite", new { token, password });
    }

    private sealed record InvitedDto(Guid Id, string Email, string Role, bool EmailSent);

    private sealed record MeDto(string TenantId, string[] Roles);
}
