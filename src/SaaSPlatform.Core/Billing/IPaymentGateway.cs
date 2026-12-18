namespace SaaSPlatform.Core.Billing;

/// <summary>The payment page for a new subscription, and the id the payment provider gave the subscription.</summary>
public sealed record SubscriptionCheckout(string SubscriptionId, string PaymentUrl);

/// <summary>
/// Talks to the payment provider (Razorpay). Tests use a fake. Nothing else in the app knows which provider is behind it.
/// Implementations throw <see cref="HttpRequestException"/> if the provider refuses or can't be reached.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>Creates a monthly Pro subscription and returns the page where the customer pays for it.</summary>
    Task<SubscriptionCheckout> CreateProSubscriptionAsync(Guid tenantId, CancellationToken cancellationToken);
}

/// <summary>Thrown when billing is used before its keys have been set. The API answers 503 instead of crashing.</summary>
#pragma warning disable CA1032 // A message is the only thing this exception needs.
public sealed class BillingNotConfiguredException(string message) : Exception(message);
#pragma warning restore CA1032
