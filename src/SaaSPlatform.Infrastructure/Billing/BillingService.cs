using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SaaSPlatform.Core.Billing;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Caching;
using SaaSPlatform.Infrastructure.Data;

namespace SaaSPlatform.Infrastructure.Billing;

public enum CheckoutStatus
{
    Started,
    AlreadySubscribed,
}

public sealed record CheckoutResult(CheckoutStatus Status, SubscriptionCheckout? Checkout = null);

public sealed record BillingInfo(Plan Plan, DateTimeOffset? PlanExpiresAt, bool HasSubscription);

public enum WebhookOutcome
{
    /// <summary>The event changed the tenant, or was a kind we don't act on. Either way it is now recorded.</summary>
    Handled,

    /// <summary>Already handled before, so skipped. Razorpay can send the same event more than once.</summary>
    Duplicate,
}

/// <summary>Starts upgrades and applies payment events from Razorpay to the tenant's plan.</summary>
public class BillingService(
    AppDbContext db,
    ITenantProvider tenantProvider,
    IPaymentGateway gateway,
    TenantPlanCache planCache,
    TimeProvider clock,
    ILogger<BillingService> logger)
{
    private Guid TenantId => tenantProvider.TenantId ?? throw new InvalidOperationException("There is no current tenant.");

    public async Task<BillingInfo> GetAsync(CancellationToken ct = default)
    {
        var tenant = await db.Tenants.SingleAsync(t => t.Id == TenantId, ct);
        return new BillingInfo(tenant.Plan, tenant.PlanExpiresAt, tenant.Plan == Plan.Pro);
    }

    /// <summary>
    /// Creates a subscription at Razorpay and remembers its id. The plan does NOT change here: it changes only when the
    /// webhook says the payment went through, because the customer may close the payment page without paying.
    /// </summary>
    public async Task<CheckoutResult> StartCheckoutAsync(CancellationToken ct = default)
    {
        var tenantId = TenantId;
        var tenant = await db.Tenants.SingleAsync(t => t.Id == tenantId, ct);
        if (tenant.Plan == Plan.Pro)
        {
            return new CheckoutResult(CheckoutStatus.AlreadySubscribed);
        }

        var checkout = await gateway.CreateProSubscriptionAsync(tenantId, ct);

        // Saved before the payment link is given out, so the webhook can always find the tenant.
        tenant.StartCheckout(checkout.SubscriptionId);
        await db.SaveChangesAsync(ct);

        return new CheckoutResult(CheckoutStatus.Started, checkout);
    }

    /// <summary>
    /// Applies one verified webhook. The caller has already checked the signature.
    /// There is no current tenant here (Razorpay is calling, not a user), so the tenant is found by subscription id.
    /// </summary>
    public async Task<WebhookOutcome> HandleWebhookAsync(string eventId, BillingEvent billingEvent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(billingEvent);

        if (await db.ProcessedWebhookEvents.AnyAsync(e => e.Id == eventId, ct))
        {
            return WebhookOutcome.Duplicate;
        }

        var tenant = billingEvent.SubscriptionId is null
            ? null
            : await db.Tenants.SingleOrDefaultAsync(t => t.RazorpaySubscriptionId == billingEvent.SubscriptionId, ct);

        if (tenant is null)
        {
            // An old subscription we replaced, or one that isn't ours. Nothing to change, and a retry would not help.
            logger.LogInformation("Webhook {EventName} ({EventId}) is for a subscription no tenant owns. Ignored.", billingEvent.Name, eventId);
        }
        else
        {
            Apply(tenant, billingEvent);
        }

        // The tenant change and the "seen this event" row are saved together, in one transaction.
        db.ProcessedWebhookEvents.Add(new ProcessedWebhookEvent { Id = eventId, EventName = billingEvent.Name, ProcessedAt = clock.GetUtcNow() });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two deliveries of the same event arrived at the same moment, and the other one saved first.
            // The primary key on the event id rejected this one, so its changes were not saved.
            db.ChangeTracker.Clear();
            if (await db.ProcessedWebhookEvents.AnyAsync(e => e.Id == eventId, ct))
            {
                return WebhookOutcome.Duplicate;
            }

            throw;
        }

        // The plan may have changed, so the cached copy is stale. Cleared after the save, so the next read sees the new plan.
        if (tenant is not null)
        {
            await planCache.InvalidateAsync(tenant.Id, ct);
        }

        return WebhookOutcome.Handled;
    }

    private static void Apply(Tenant tenant, BillingEvent billingEvent)
    {
        switch (billingEvent.Type)
        {
            case BillingEventType.SubscriptionPaid:
                tenant.ActivatePro(billingEvent.PaidUntil!.Value);
                break;
            case BillingEventType.SubscriptionHalted:
                tenant.SuspendPro();
                break;
            case BillingEventType.SubscriptionEnded:
                tenant.EndSubscription();
                break;
            default:
                break;
        }
    }
}
