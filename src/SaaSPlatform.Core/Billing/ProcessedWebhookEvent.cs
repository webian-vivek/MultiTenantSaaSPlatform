namespace SaaSPlatform.Core.Billing;

/// <summary>
/// Remembers a webhook that was already handled. Razorpay can send the same event more than once, and its
/// X-Razorpay-Event-Id header is the same every time, so seeing an id twice means "skip it".
/// </summary>
public class ProcessedWebhookEvent
{
    public const int MaxIdLength = 100;

    public string Id { get; set; } = string.Empty;

    public string EventName { get; set; } = string.Empty;

    public DateTimeOffset ProcessedAt { get; set; }
}
