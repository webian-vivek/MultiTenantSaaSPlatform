using SaaSPlatform.Core.Tenants;
using Shouldly;

namespace SaaSPlatform.UnitTests.Tenants;

public class InviteTokenTests
{
    [Fact]
    public void The_stored_hash_is_not_the_token_but_matches_it()
    {
        var (token, hash) = InviteTokens.Create();

        hash.ShouldNotBe(token);
        InviteTokens.Hash(token).ShouldBe(hash);
    }

    [Fact]
    public void Every_token_is_different()
    {
        InviteTokens.Create().Token.ShouldNotBe(InviteTokens.Create().Token);
    }

    [Fact]
    public void A_token_is_long_enough_to_be_unguessable_and_safe_in_a_url()
    {
        var (token, _) = InviteTokens.Create();

        token.Length.ShouldBeGreaterThanOrEqualTo(43); // 32 random bytes, Base64Url encoded
        token.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_').ShouldBeTrue();
    }

    [Fact]
    public void An_invitation_is_pending_until_it_is_used_or_expires()
    {
        var now = new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
        var invitation = new Invitation { ExpiresAt = now.AddDays(7) };

        invitation.IsPending(now).ShouldBeTrue();
        invitation.IsPending(now.AddDays(7)).ShouldBeFalse();
        invitation.AcceptedAt = now;
        invitation.IsPending(now).ShouldBeFalse();
    }
}
