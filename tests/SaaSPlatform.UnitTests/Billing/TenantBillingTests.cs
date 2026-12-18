using SaaSPlatform.Core.Tenants;
using Shouldly;

namespace SaaSPlatform.UnitTests.Billing;

public class TenantBillingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset PaidUntil = Now.AddDays(30);

    private static Tenant NewTenant() => Tenant.Create("Acme", Now);

    [Fact]
    public void Starting_checkout_remembers_the_subscription_but_does_not_change_the_plan()
    {
        var tenant = NewTenant();

        tenant.StartCheckout("sub_1");

        tenant.RazorpaySubscriptionId.ShouldBe("sub_1");
        tenant.Plan.ShouldBe(Plan.Free);
    }

    [Fact]
    public void A_payment_makes_the_tenant_Pro_until_the_end_of_the_period()
    {
        var tenant = NewTenant();
        tenant.StartCheckout("sub_1");

        tenant.ActivatePro(PaidUntil);

        tenant.Plan.ShouldBe(Plan.Pro);
        tenant.PlanExpiresAt.ShouldBe(PaidUntil);
    }

    [Fact]
    public void A_renewal_moves_the_end_date_forward()
    {
        var tenant = NewTenant();
        tenant.StartCheckout("sub_1");
        tenant.ActivatePro(PaidUntil);

        tenant.ActivatePro(PaidUntil.AddDays(30));

        tenant.PlanExpiresAt.ShouldBe(PaidUntil.AddDays(30));
    }

    [Fact]
    public void Going_Pro_without_a_subscription_is_a_mistake()
    {
        Should.Throw<InvalidOperationException>(() => NewTenant().ActivatePro(PaidUntil));
    }

    [Fact]
    public void A_failed_payment_drops_to_Free_but_keeps_the_subscription_so_a_later_payment_can_restore_Pro()
    {
        var tenant = NewTenant();
        tenant.StartCheckout("sub_1");
        tenant.ActivatePro(PaidUntil);

        tenant.SuspendPro();

        tenant.Plan.ShouldBe(Plan.Free);
        tenant.PlanExpiresAt.ShouldBeNull();
        tenant.RazorpaySubscriptionId.ShouldBe("sub_1");

        tenant.ActivatePro(PaidUntil.AddDays(30));
        tenant.Plan.ShouldBe(Plan.Pro);
    }

    [Fact]
    public void Ending_the_subscription_drops_to_Free_and_unlinks_it()
    {
        var tenant = NewTenant();
        tenant.StartCheckout("sub_1");
        tenant.ActivatePro(PaidUntil);

        tenant.EndSubscription();

        tenant.Plan.ShouldBe(Plan.Free);
        tenant.PlanExpiresAt.ShouldBeNull();
        tenant.RazorpaySubscriptionId.ShouldBeNull();
    }

    [Fact]
    public void Starting_checkout_again_replaces_the_subscription_id()
    {
        var tenant = NewTenant();
        tenant.StartCheckout("sub_old");

        tenant.StartCheckout("sub_new");

        tenant.RazorpaySubscriptionId.ShouldBe("sub_new");
    }
}
