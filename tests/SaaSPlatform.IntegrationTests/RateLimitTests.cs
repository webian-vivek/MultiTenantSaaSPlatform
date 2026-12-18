using System.Net;
using System.Net.Http.Json;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class RateLimitTests
{
    private static async Task<int> CallsUntilRefusedAsync(HttpClient client, int max)
    {
        for (var i = 1; i <= max; i++)
        {
            if ((await client.GetAsync("/api/projects")).StatusCode == HttpStatusCode.TooManyRequests)
            {
                return i - 1;
            }
        }

        return max;
    }

    [Fact]
    public async Task A_free_tenant_is_refused_after_its_limit_with_429_and_retry_after()
    {
        await using var factory = new ApiFactory(("RateLimiting:FreePerMinute", "5"));
        using var acme = await factory.SignUpAndLoginAsync("Acme", "owner@acme.test");

        (await CallsUntilRefusedAsync(acme, 50)).ShouldBe(5);

        var refused = await acme.GetAsync("/api/projects");
        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        refused.Headers.RetryAfter.ShouldNotBeNull();
    }

    [Fact]
    public async Task One_tenant_using_up_its_limit_does_not_affect_another()
    {
        await using var factory = new ApiFactory(("RateLimiting:FreePerMinute", "5"));
        using var noisy = await factory.SignUpAndLoginAsync("Noisy", "owner@noisy.test");
        using var quiet = await factory.SignUpAndLoginAsync("Quiet", "owner@quiet.test");

        await CallsUntilRefusedAsync(noisy, 50);

        (await quiet.GetAsync("/api/projects")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Users_of_the_same_tenant_share_one_limit()
    {
        await using var factory = new ApiFactory(("RateLimiting:FreePerMinute", "8"));
        using var owner = await factory.SignUpAndLoginAsync("Acme", "owner@acme.test");
        using var member = await factory.AddUserAsync(owner, "member@acme.test", "Member");

        // The invitation calls above already used some of the 8. Spend the rest through two different users.
        var spent = 0;
        while (spent < 20 && (await (spent % 2 == 0 ? owner : member).GetAsync("/api/projects")).StatusCode != HttpStatusCode.TooManyRequests)
        {
            spent++;
        }

        spent.ShouldBeLessThan(8);
        (await owner.GetAsync("/api/projects")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await member.GetAsync("/api/projects")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task A_pro_tenant_gets_the_higher_limit()
    {
        await using var factory = new ApiFactory(("RateLimiting:FreePerMinute", "3"), ("RateLimiting:ProPerMinute", "10"));
        using var acme = await factory.SignUpAndLoginAsync("Acme", "owner@acme.test");
        await factory.UpgradeToProAsync("Acme");
        // Free would stop at 3. Pro goes past that, so the answer must be more than 3 (minus the calls already made).
        (await CallsUntilRefusedAsync(acme, 50)).ShouldBeGreaterThan(3);
    }

    [Fact]
    public async Task Callers_without_a_token_are_limited_per_ip()
    {
        await using var factory = new ApiFactory(("RateLimiting:AnonymousPerMinute", "4"));
        using var anonymous = factory.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 6; i++)
        {
            statuses.Add((await anonymous.PostAsJsonAsync("/api/auth/login", new { email = "nobody@x.test", password = "wrong-password" })).StatusCode);
        }

        statuses.Count(s => s == HttpStatusCode.TooManyRequests).ShouldBe(2);
    }

    [Fact]
    public async Task Health_checks_and_the_webhook_are_never_limited()
    {
        await using var factory = new ApiFactory(("RateLimiting:AnonymousPerMinute", "1"));
        using var anonymous = factory.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            (await anonymous.GetAsync("/health/live")).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await factory.PostWebhookAsync("{}", $"evt_{i}", signatureOverride: "bad")).StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
        }
    }
}
