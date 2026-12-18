namespace SaaSPlatform.Infrastructure.Billing;

/// <summary>
/// Razorpay settings. Keep the real values out of committed files: use dotnet user-secrets or environment variables
/// (Razorpay__KeyId, Razorpay__KeySecret, Razorpay__WebhookSecret, Razorpay__ProPlanId).
/// </summary>
public sealed class RazorpayOptions
{
    public const string SectionName = "Razorpay";

    public string BaseUrl { get; set; } = "https://api.razorpay.com/v1/";

    /// <summary>The test key id from the Razorpay dashboard (starts with rzp_test_).</summary>
    public string KeyId { get; set; } = string.Empty;

    public string KeySecret { get; set; } = string.Empty;

    /// <summary>The secret you type in when you add the webhook in the dashboard. It is not the key secret.</summary>
    public string WebhookSecret { get; set; } = string.Empty;

    /// <summary>The id of the monthly Pro plan you create in the dashboard (starts with plan_). The price lives there, not in code.</summary>
    public string ProPlanId { get; set; } = string.Empty;

    /// <summary>How many monthly charges the subscription runs for. 120 is ten years.</summary>
    public int TotalCount { get; set; } = 120;
}
