using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SaaSPlatform.Core;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class BillingTests : IAsyncLifetime
{
    // 2026-01-18 00:00:00 UTC, the end of the period that was just paid.
    private const long PeriodEnd = 1768694400;

    private readonly ApiFactory _factory = new();
    private HttpClient _owner = null!;

    public async Task InitializeAsync() => _owner = await _factory.SignUpAndLoginAsync("Acme", "owner@acme.test");

    public async Task DisposeAsync()
    {
        _owner.Dispose();
        await _factory.DisposeAsync();
    }

    /// <summary>The part of a Razorpay subscription webhook the app reads.</summary>
    private static string Event(string name, string subscriptionId, long? currentEnd = PeriodEnd) =>
        JsonSerializer.Serialize(new
        {
            entity = "event",
            @event = name,
            payload = new { subscription = new { entity = new { id = subscriptionId, current_end = currentEnd } } },
        });

    private async Task<string> StartCheckoutAsync(HttpClient? client = null)
    {
        var response = await (client ?? _owner).PostAsync("/api/billing/checkout", content: null);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<CheckoutDto>())!.SubscriptionId;
    }

    private async Task<BillingDto> BillingAsync() => (await _owner.GetFromJsonAsync<BillingDto>("/api/billing"))!;

    // ---- checkout ----

    [Fact]
    public async Task The_owner_gets_a_payment_link_and_the_plan_does_not_change_yet()
    {
        var response = await _owner.PostAsync("/api/billing/checkout", content: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var checkout = await response.Content.ReadFromJsonAsync<CheckoutDto>();
        checkout!.PaymentUrl.ShouldStartWith("https://rzp.test/");
        _factory.Payments.RequestedBy.Count.ShouldBe(1);

        // Paying is the customer's step. Until the webhook says it worked, the tenant is still on Free.
        (await BillingAsync()).Plan.ShouldBe("Free");
    }

    [Fact]
    public async Task Admins_and_members_cannot_start_a_checkout_or_see_billing()
    {
        await _factory.UpgradeToProAsync("Acme"); // room for two more users
        using var admin = await _factory.AddUserAsync(_owner, "admin@acme.test", Roles.Admin);
        using var member = await _factory.AddUserAsync(_owner, "member@acme.test", Roles.Member);

        (await admin.PostAsync("/api/billing/checkout", content: null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.PostAsync("/api/billing/checkout", content: null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await admin.GetAsync("/api/billing")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        _factory.Payments.RequestedBy.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_tenant_that_is_already_Pro_gets_409()
    {
        await _factory.UpgradeToProAsync("Acme");

        (await _owner.PostAsync("/api/billing/checkout", content: null)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task When_Razorpay_fails_the_answer_is_502_and_nothing_is_saved()
    {
        _factory.Payments.Failure = new HttpRequestException("Razorpay is down");

        (await _owner.PostAsync("/api/billing/checkout", content: null)).StatusCode.ShouldBe(HttpStatusCode.BadGateway);

        // The user can simply try again.
        _factory.Payments.Failure = null;
        await StartCheckoutAsync();
    }

    [Fact]
    public async Task Billing_that_is_not_set_up_answers_503()
    {
        _factory.Payments.Failure = new SaaSPlatform.Core.Billing.BillingNotConfiguredException("Razorpay is not configured.");

        (await _owner.PostAsync("/api/billing/checkout", content: null)).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    // ---- webhook: who may call it ----

    [Fact]
    public async Task A_webhook_with_a_wrong_signature_is_rejected_and_changes_nothing()
    {
        var subscription = await StartCheckoutAsync();

        var response = await _factory.PostWebhookAsync(Event("subscription.charged", subscription), "evt_1", signatureOverride: new string('0', 64));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await BillingAsync()).Plan.ShouldBe("Free");
    }

    [Fact]
    public async Task A_webhook_without_a_signature_or_an_event_id_is_rejected()
    {
        var subscription = await StartCheckoutAsync();
        var json = Event("subscription.charged", subscription);

        (await _factory.PostWebhookAsync(json, "evt_1", signatureOverride: "")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await _factory.PostWebhookAsync(json, eventId: "")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_signed_body_that_is_not_json_is_rejected()
    {
        (await _factory.PostWebhookAsync("this is not json", "evt_1")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---- webhook: what it does ----

    [Fact]
    public async Task A_successful_charge_makes_the_tenant_Pro_until_the_end_of_the_period()
    {
        var subscription = await StartCheckoutAsync();

        var response = await _factory.PostWebhookAsync(Event("subscription.charged", subscription), "evt_1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var billing = await BillingAsync();
        billing.Plan.ShouldBe("Pro");
        billing.HasSubscription.ShouldBeTrue();
        billing.PlanExpiresAt.ShouldBe(DateTimeOffset.FromUnixTimeSeconds(PeriodEnd));
    }

    [Fact]
    public async Task Pro_lifts_the_free_limits_straight_away()
    {
        for (var i = 1; i <= 5; i++)
        {
            await _owner.PostAsJsonAsync("/api/projects", new { name = $"Project {i}" });
        }

        (await _owner.PostAsJsonAsync("/api/projects", new { name = "Sixth" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var subscription = await StartCheckoutAsync();
        await _factory.PostWebhookAsync(Event("subscription.charged", subscription), "evt_1");

        (await _owner.PostAsJsonAsync("/api/projects", new { name = "Sixth" })).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_renewal_moves_the_end_date_forward()
    {
        var subscription = await StartCheckoutAsync();
        await _factory.PostWebhookAsync(Event("subscription.charged", subscription), "evt_1");

        await _factory.PostWebhookAsync(Event("subscription.charged", subscription, PeriodEnd + 30 * 86400), "evt_2");

        (await BillingAsync()).PlanExpiresAt.ShouldBe(DateTimeOffset.FromUnixTimeSeconds(PeriodEnd + 30 * 86400));
    }

    [Fact]
    public async Task The_same_event_sent_twice_is_applied_once()
    {
        var subscription = await StartCheckoutAsync();
        await _factory.PostWebhookAsync(Event("subscription.charged", subscription), "evt_charged");
        await _factory.PostWebhookAsync(Event("subscription.halted", subscription), "evt_halted");
        (await BillingAsync()).Plan.ShouldBe("Free");

        // Razorpay delivers the old "charged" event again. It must not put the tenant back on Pro.
        var replay = await _factory.PostWebhookAsync(Event("subscription.charged", subscription), "evt_charged");

        replay.StatusCode.ShouldBe(HttpStatusCode.OK); // answered 200, so Razorpay stops retrying
        (await BillingAsync()).Plan.ShouldBe("Free");
    }

    [Fact]
    public async Task A_halted_subscription_drops_to_Free_and_a_later_payment_brings_Pro_back()
    {
        var subscription = await StartCheckoutAsync();
        await _factory.PostWebhookAsync(Event("subscription.charged", subscription), "evt_1");

        await _factory.PostWebhookAsync(Event("subscription.halted", subscription), "evt_2");
        var halted = await BillingAsync();
        halted.Plan.ShouldBe("Free");
        halted.PlanExpiresAt.ShouldBeNull();

        // The customer fixed their card and Razorpay charged again.
        await _factory.PostWebhookAsync(Event("subscription.charged", subscription), "evt_3");
        (await BillingAsync()).Plan.ShouldBe("Pro");
    }

    [Fact]
    public async Task A_failed_attempt_that_will_be_retried_does_not_downgrade()
    {
        var subscription = await StartCheckoutAsync();
        await _factory.PostWebhookAsync(Event("subscription.charged", subscription), "evt_1");

        await _factory.PostWebhookAsync(Event("subscription.pending", subscription), "evt_2");

        (await BillingAsync()).Plan.ShouldBe("Pro");
    }

    [Theory]
    [InlineData("subscription.cancelled")]
    [InlineData("subscription.completed")]
    public async Task A_cancelled_or_completed_subscription_drops_to_Free_and_the_tenant_can_subscribe_again(string ending)
    {
        var subscription = await StartCheckoutAsync();
        await _factory.PostWebhookAsync(Event("subscription.charged", subscription), "evt_1");

        await _factory.PostWebhookAsync(Event(ending, subscription), "evt_2");

        var billing = await BillingAsync();
        billing.Plan.ShouldBe("Free");
        billing.HasSubscription.ShouldBeFalse();
        await StartCheckoutAsync();
    }

    [Fact]
    public async Task Events_for_a_subscription_nobody_owns_are_ignored()
    {
        var response = await _factory.PostWebhookAsync(Event("subscription.charged", "sub_unknown"), "evt_1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await BillingAsync()).Plan.ShouldBe("Free");
    }

    [Fact]
    public async Task An_abandoned_checkout_cannot_upgrade_the_tenant_after_a_new_one_was_started()
    {
        var abandoned = await StartCheckoutAsync();
        var current = await StartCheckoutAsync(); // replaces the first one

        await _factory.PostWebhookAsync(Event("subscription.charged", abandoned), "evt_1");
        (await BillingAsync()).Plan.ShouldBe("Free");

        await _factory.PostWebhookAsync(Event("subscription.charged", current), "evt_2");
        (await BillingAsync()).Plan.ShouldBe("Pro");
    }

    [Fact]
    public async Task One_tenants_payment_does_not_upgrade_another()
    {
        using var other = await _factory.SignUpAndLoginAsync("Globex", "owner@globex.test");
        var mine = await StartCheckoutAsync();
        await StartCheckoutAsync(other);

        await _factory.PostWebhookAsync(Event("subscription.charged", mine), "evt_1");

        (await BillingAsync()).Plan.ShouldBe("Pro");
        (await other.GetFromJsonAsync<BillingDto>("/api/billing"))!.Plan.ShouldBe("Free");
    }

    [Fact]
    public async Task Charges_without_an_end_date_and_unknown_event_types_change_nothing()
    {
        var subscription = await StartCheckoutAsync();

        (await _factory.PostWebhookAsync(Event("subscription.charged", subscription, currentEnd: null), "evt_1")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await _factory.PostWebhookAsync("""{"event":"payment.authorized","payload":{}}""", "evt_2")).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await BillingAsync()).Plan.ShouldBe("Free");
    }

    private sealed record CheckoutDto(string SubscriptionId, string PaymentUrl);

    private sealed record BillingDto(string Plan, DateTimeOffset? PlanExpiresAt, bool HasSubscription);
}
