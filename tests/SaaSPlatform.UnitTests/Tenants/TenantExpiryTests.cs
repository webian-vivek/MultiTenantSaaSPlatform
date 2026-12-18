using SaaSPlatform.Core.Tenants;
using Shouldly;

namespace SaaSPlatform.UnitTests.Tenants;

public class TenantExpiryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    private static Tenant ProUntil(DateTimeOffset paidUntil)
    {
        var tenant = Tenant.Create("Acme", Now);
        tenant.StartCheckout("sub_1");
        tenant.ActivatePro(paidUntil);
        return tenant;
    }

    [Fact]
    public void A_free_tenant_is_never_expired()
    {
        Tenant.Create("Acme", Now).ExpireIfOverdue(Now.AddYears(5)).ShouldBeFalse();
    }

    [Fact]
    public void A_pro_tenant_inside_its_paid_period_stays_pro()
    {
        var tenant = ProUntil(Now.AddDays(5));

        tenant.ExpireIfOverdue(Now).ShouldBeFalse();
        tenant.Plan.ShouldBe(Plan.Pro);
    }

    [Fact]
    public void A_pro_tenant_just_past_its_date_gets_the_grace_period()
    {
        var tenant = ProUntil(Now);

        tenant.ExpireIfOverdue(Now.AddDays(1)).ShouldBeFalse();
        tenant.Plan.ShouldBe(Plan.Pro);
    }

    [Fact]
    public void Exactly_at_the_end_of_the_grace_period_it_still_stays_pro()
    {
        var tenant = ProUntil(Now);

        tenant.ExpireIfOverdue(Now + Tenant.ExpiryGrace).ShouldBeFalse();
    }

    [Fact]
    public void Past_the_grace_period_the_tenant_goes_back_to_free()
    {
        var tenant = ProUntil(Now);

        tenant.ExpireIfOverdue(Now + Tenant.ExpiryGrace + TimeSpan.FromSeconds(1)).ShouldBeTrue();

        tenant.Plan.ShouldBe(Plan.Free);
        tenant.PlanExpiresAt.ShouldBeNull();
    }

    [Fact]
    public void The_subscription_is_kept_so_a_late_payment_can_restore_pro()
    {
        var tenant = ProUntil(Now);
        tenant.ExpireIfOverdue(Now.AddDays(10));

        tenant.RazorpaySubscriptionId.ShouldBe("sub_1");

        tenant.ActivatePro(Now.AddDays(40));
        tenant.Plan.ShouldBe(Plan.Pro);
    }
}
