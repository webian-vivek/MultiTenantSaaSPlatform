using System.Text.Json;
using SaaSPlatform.Core.Billing;
using Shouldly;

namespace SaaSPlatform.UnitTests.Billing;

public class BillingEventParserTests
{
    // 2026-01-18 00:00:00 UTC
    private const long CurrentEnd = 1768694400;

    private static string Event(string name, string subscriptionId = "sub_123", string? currentEnd = "1768694400") => $$"""
        {
          "entity": "event",
          "account_id": "acc_1",
          "event": "{{name}}",
          "payload": {
            "subscription": {
              "entity": {
                "id": "{{subscriptionId}}",
                "status": "active",
                "current_end": {{currentEnd ?? "null"}},
                "notes": { "tenant_id": "someone-else" }
              }
            }
          }
        }
        """;

    [Theory]
    [InlineData("subscription.charged")]
    [InlineData("subscription.activated")]
    public void Charged_and_activated_mean_paid_until_the_end_of_the_period(string name)
    {
        var result = BillingEventParser.Parse(Event(name));

        result.Type.ShouldBe(BillingEventType.SubscriptionPaid);
        result.SubscriptionId.ShouldBe("sub_123");
        result.PaidUntil.ShouldBe(DateTimeOffset.FromUnixTimeSeconds(CurrentEnd));
    }

    [Fact]
    public void A_charge_without_an_end_date_is_not_acted_on()
    {
        BillingEventParser.Parse(Event("subscription.charged", currentEnd: null)).Type.ShouldBe(BillingEventType.Other);
    }

    [Fact]
    public void Halted_means_payment_failed_for_good()
    {
        BillingEventParser.Parse(Event("subscription.halted")).Type.ShouldBe(BillingEventType.SubscriptionHalted);
    }

    [Theory]
    [InlineData("subscription.cancelled")]
    [InlineData("subscription.completed")]
    public void Cancelled_and_completed_end_the_subscription(string name)
    {
        BillingEventParser.Parse(Event(name)).Type.ShouldBe(BillingEventType.SubscriptionEnded);
    }

    [Theory]
    [InlineData("subscription.pending")] // a failed attempt that Razorpay will retry
    [InlineData("subscription.paused")]
    [InlineData("payment.failed")]
    [InlineData("something.new")]
    public void Other_events_are_recognised_but_not_acted_on(string name)
    {
        BillingEventParser.Parse(Event(name)).Type.ShouldBe(BillingEventType.Other);
    }

    [Fact]
    public void The_tenant_is_never_taken_from_the_notes()
    {
        // The notes say "someone-else", but the parser only reports the subscription id. The app matches the tenant by that id.
        var result = BillingEventParser.Parse(Event("subscription.charged"));

        result.ShouldBe(new BillingEvent("subscription.charged", BillingEventType.SubscriptionPaid, "sub_123", DateTimeOffset.FromUnixTimeSeconds(CurrentEnd)));
    }

    [Fact]
    public void An_event_without_a_subscription_has_no_subscription_id()
    {
        var result = BillingEventParser.Parse("""{"event":"payment.failed","payload":{"payment":{"entity":{"id":"pay_1"}}}}""");

        result.SubscriptionId.ShouldBeNull();
    }

    [Fact]
    public void Invalid_json_throws()
    {
        Should.Throw<JsonException>(() => BillingEventParser.Parse("not json"));
    }
}
