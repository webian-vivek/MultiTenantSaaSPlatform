using SaaSPlatform.Core.Billing;

namespace SaaSPlatform.IntegrationTests;

/// <summary>Stands in for Razorpay: hands out a payment link and remembers which tenant asked.</summary>
public sealed class FakePaymentGateway : IPaymentGateway
{
    private int _count;

    public List<Guid> RequestedBy { get; } = [];

    /// <summary>When set, creating a subscription fails the way the real gateway does when Razorpay refuses or is down.</summary>
    public Exception? Failure { get; set; }

    public Task<SubscriptionCheckout> CreateProSubscriptionAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        RequestedBy.Add(tenantId);
        var id = $"sub_fake{++_count}";
        return Task.FromResult(new SubscriptionCheckout(id, $"https://rzp.test/i/{id}"));
    }
}
