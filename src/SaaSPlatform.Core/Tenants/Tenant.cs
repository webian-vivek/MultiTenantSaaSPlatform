namespace SaaSPlatform.Core.Tenants;

/// <summary>
/// One customer organisation. Every project, task and user belongs to exactly one tenant,
/// and the tenant's Id is what keeps their data apart from everyone else's.
/// </summary>
public class Tenant
{
    public const int MaxNameLength = 100;

    // For EF Core.
    private Tenant()
    {
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>A URL-friendly, unique version of the name, such as "acme-ltd". Two organisations can't share one.</summary>
    public string Slug { get; private set; } = string.Empty;

    public Plan Plan { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The Razorpay subscription for this tenant, once checkout has started. Webhooks are matched to the tenant by this id.</summary>
    public string? RazorpaySubscriptionId { get; private set; }

    /// <summary>Until when the Pro plan is paid for. Null on the Free plan. A daily job later downgrades tenants whose date has passed.</summary>
    public DateTimeOffset? PlanExpiresAt { get; private set; }

    /// <summary>
    /// Checkout has started: a subscription exists at Razorpay, but nothing is paid yet, so the plan does not change.
    /// Starting again replaces the id, so events from the abandoned subscription no longer match this tenant.
    /// </summary>
    public void StartCheckout(string subscriptionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        RazorpaySubscriptionId = subscriptionId;
    }

    /// <summary>A payment succeeded: Pro until the end of the period that was paid. Setting the same state again changes nothing.</summary>
    public void ActivatePro(DateTimeOffset paidUntil)
    {
        if (RazorpaySubscriptionId is null)
        {
            throw new InvalidOperationException("A tenant needs a subscription before it can be on the Pro plan.");
        }

        Plan = Plan.Pro;
        PlanExpiresAt = paidUntil;
    }

    /// <summary>
    /// How long after the paid period ends a tenant keeps Pro before the daily job downgrades it. The renewal charge and its webhook
    /// normally arrive within minutes, so this only protects against a late or missed webhook.
    /// </summary>
    public static readonly TimeSpan ExpiryGrace = TimeSpan.FromDays(2);

    /// <summary>
    /// Downgrades a Pro tenant whose paid period ended more than <see cref="ExpiryGrace"/> ago, because no renewal webhook arrived.
    /// Like a failed payment, it keeps the subscription, so a late "charged" event still restores Pro.
    /// </summary>
    /// <returns>True if the tenant was downgraded.</returns>
    public bool ExpireIfOverdue(DateTimeOffset now)
    {
        if (Plan != Plan.Pro || PlanExpiresAt is not { } expiresAt || now <= expiresAt + ExpiryGrace)
        {
            return false;
        }

        SuspendPro();
        return true;
    }

    /// <summary>
    /// Payment failed for good. Back to Free, but the subscription is kept,
    /// so a later successful charge (the customer fixed their card) puts the tenant back on Pro.
    /// </summary>
    public void SuspendPro()
    {
        Plan = Plan.Free;
        PlanExpiresAt = null;
    }

    /// <summary>The subscription is over (cancelled or completed). Back to Free and unlinked, so the tenant can subscribe again.</summary>
    public void EndSubscription()
    {
        Plan = Plan.Free;
        PlanExpiresAt = null;
        RazorpaySubscriptionId = null;
    }

    /// <summary>Every new organisation starts on the Free plan.</summary>
    public static Tenant Create(string name, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var trimmed = name.Trim();
        if (trimmed.Length > MaxNameLength)
        {
            throw new ArgumentException($"The organisation name can be at most {MaxNameLength} characters.", nameof(name));
        }

        var slug = SlugGenerator.FromName(trimmed);
        if (slug.Length == 0)
        {
            throw new ArgumentException("The organisation name needs at least one letter or digit.", nameof(name));
        }

        return new Tenant
        {
            // Guid.CreateVersion7 is time-ordered, so new rows go to the end of the index instead of random pages.
            Id = Guid.CreateVersion7(now),
            Name = trimmed,
            Slug = slug,
            Plan = Plan.Free,
            CreatedAt = now,
        };
    }
}
