using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SaaSPlatform.Core.Billing;

namespace SaaSPlatform.Infrastructure.Billing;

/// <summary>
/// Creates subscriptions with Razorpay's REST API (POST /v1/subscriptions), using plain HttpClient.
/// No retries on purpose: creating a subscription is not idempotent, so a retry after a timeout could create two.
/// The caller sees the failure and the user can simply try again.
/// </summary>
public sealed class RazorpayPaymentGateway(HttpClient http, IOptions<RazorpayOptions> options) : IPaymentGateway
{
    public async Task<SubscriptionCheckout> CreateProSubscriptionAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.KeyId) || string.IsNullOrWhiteSpace(settings.KeySecret) || string.IsNullOrWhiteSpace(settings.ProPlanId))
        {
            throw new BillingNotConfiguredException("Razorpay is not configured. Set Razorpay:KeyId, Razorpay:KeySecret and Razorpay:ProPlanId.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "subscriptions")
        {
            Content = JsonContent.Create(new
            {
                plan_id = settings.ProPlanId,
                total_count = settings.TotalCount,
                quantity = 1,
                customer_notify = true, // Razorpay emails the customer the payment link and receipts
                notes = new { tenant_id = tenantId }, // for people reading the dashboard. The app matches by subscription id, not by this.
            }),
        };

        // HTTP Basic: the key id is the user name and the key secret is the password.
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{settings.KeyId}:{settings.KeySecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var id = body.RootElement.GetProperty("id").GetString();
        var shortUrl = body.RootElement.GetProperty("short_url").GetString();
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(shortUrl))
        {
            throw new HttpRequestException("Razorpay answered without a subscription id or payment link.");
        }

        return new SubscriptionCheckout(id, shortUrl);
    }
}
