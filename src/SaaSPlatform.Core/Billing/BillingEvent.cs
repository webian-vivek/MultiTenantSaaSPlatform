using System.Text.Json;

namespace SaaSPlatform.Core.Billing;

public enum BillingEventType
{
    /// <summary>The subscription was charged successfully, or became active. The tenant is paid up until <see cref="BillingEvent.PaidUntil"/>.</summary>
    SubscriptionPaid,

    /// <summary>Razorpay gave up retrying a failed payment. The tenant drops to Free, and returns if the customer fixes the payment.</summary>
    SubscriptionHalted,

    /// <summary>The subscription was cancelled or ran all its billing cycles.</summary>
    SubscriptionEnded,

    /// <summary>Any other event (a failed attempt that will be retried, a pause, a refund...). Nothing to do.</summary>
    Other,
}

/// <summary>What the app needs from a Razorpay webhook. Everything else in the message is ignored.</summary>
public sealed record BillingEvent(string Name, BillingEventType Type, string? SubscriptionId, DateTimeOffset? PaidUntil);

/// <summary>Reads a Razorpay webhook body. Pure code with no database, so it is easy to unit test.</summary>
public static class BillingEventParser
{
    /// <exception cref="JsonException">The body is not valid JSON.</exception>
    public static BillingEvent Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var name = Text(root, "event") ?? string.Empty;

        // The subscription is at payload.subscription.entity. We match it by its id, which we stored when we created it.
        // The notes inside it are NOT trusted to pick a tenant.
        string? subscriptionId = null;
        DateTimeOffset? currentEnd = null;
        if (root.TryGetProperty("payload", out var payload)
            && payload.TryGetProperty("subscription", out var subscription)
            && subscription.TryGetProperty("entity", out var entity))
        {
            subscriptionId = Text(entity, "id");
            if (entity.TryGetProperty("current_end", out var end) && end.ValueKind == JsonValueKind.Number && end.TryGetInt64(out var unixSeconds))
            {
                currentEnd = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            }
        }

        var type = name switch
        {
            // "charged" fires for every successful payment. "activated" fires when a subscription starts, or comes back after being halted.
            // Both mean "paid up", and handling both is harmless because setting the same state twice changes nothing.
            "subscription.charged" or "subscription.activated" when currentEnd is not null => BillingEventType.SubscriptionPaid,
            "subscription.halted" => BillingEventType.SubscriptionHalted,
            "subscription.cancelled" or "subscription.completed" => BillingEventType.SubscriptionEnded,
            _ => BillingEventType.Other,
        };

        return new BillingEvent(name, type, subscriptionId, currentEnd);
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
