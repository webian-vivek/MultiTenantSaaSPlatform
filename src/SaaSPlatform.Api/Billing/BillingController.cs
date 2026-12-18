using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SaaSPlatform.Api.Auth;
using SaaSPlatform.Core.Billing;
using SaaSPlatform.Infrastructure.Billing;

namespace SaaSPlatform.Api.Billing;

public sealed record CheckoutResponse(string SubscriptionId, string PaymentUrl);

public sealed record BillingResponse(string Plan, DateTimeOffset? PlanExpiresAt, bool HasSubscription);

[ApiController]
[Route("api/billing")]
public class BillingController(BillingService billing, IOptions<RazorpayOptions> razorpay, ILogger<BillingController> logger) : ControllerBase
{
    /// <summary>Your plan, and until when Pro is paid for. Owner only.</summary>
    [HttpGet]
    [Authorize(Policy = Policies.CanManageBilling)]
    public async Task<BillingResponse> Get(CancellationToken ct)
    {
        var info = await billing.GetAsync(ct);
        return new BillingResponse(info.Plan.ToString(), info.PlanExpiresAt, info.HasSubscription);
    }

    /// <summary>
    /// Starts an upgrade to Pro. Returns the Razorpay page where the Owner pays. The plan changes only after the payment
    /// succeeds and Razorpay calls the webhook below.
    /// </summary>
    [HttpPost("checkout")]
    [Authorize(Policy = Policies.CanManageBilling)]
    public async Task<IActionResult> Checkout(CancellationToken ct)
    {
        try
        {
            var result = await billing.StartCheckoutAsync(ct);
            return result.Status == CheckoutStatus.AlreadySubscribed
                ? Problem("This organisation is already on the Pro plan.", statusCode: StatusCodes.Status409Conflict)
                : StatusCode(StatusCodes.Status201Created, new CheckoutResponse(result.Checkout!.SubscriptionId, result.Checkout.PaymentUrl));
        }
        catch (BillingNotConfiguredException ex)
        {
            return Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Razorpay refused or could not be reached while creating a subscription.");
            return Problem("The payment provider could not be reached. Please try again.", statusCode: StatusCodes.Status502BadGateway);
        }
    }

    /// <summary>
    /// Razorpay calls this after payments. There is no login here: the signature is the proof it really is Razorpay.
    /// A repeated event (same X-Razorpay-Event-Id) is answered with 200 and skipped.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("webhook")]
    public async Task<IActionResult> Webhook(CancellationToken ct)
    {
        var secret = razorpay.Value.WebhookSecret;
        if (string.IsNullOrWhiteSpace(secret))
        {
            // Never accept unsigned calls just because no secret is set.
            return Problem("The Razorpay webhook secret is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        // The signature covers the exact bytes Razorpay sent, so read the raw body and don't let anything re-format it.
        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer, ct);
        var body = buffer.ToArray();

        if (!WebhookSignature.IsValid(body, Request.Headers["X-Razorpay-Signature"].ToString(), secret))
        {
            return Problem("The webhook signature is not valid.", statusCode: StatusCodes.Status400BadRequest);
        }

        var eventId = Request.Headers["X-Razorpay-Event-Id"].ToString();
        if (string.IsNullOrWhiteSpace(eventId) || eventId.Length > ProcessedWebhookEvent.MaxIdLength)
        {
            return Problem("The X-Razorpay-Event-Id header is missing or too long.", statusCode: StatusCodes.Status400BadRequest);
        }

        BillingEvent billingEvent;
        try
        {
            billingEvent = BillingEventParser.Parse(Encoding.UTF8.GetString(body));
        }
        catch (JsonException)
        {
            return Problem("The webhook body is not valid JSON.", statusCode: StatusCodes.Status400BadRequest);
        }

        var outcome = await billing.HandleWebhookAsync(eventId, billingEvent, ct);
        logger.LogInformation("Webhook {EventName} ({EventId}): {Outcome}", billingEvent.Name, eventId, outcome);
        return Ok();
    }
}
