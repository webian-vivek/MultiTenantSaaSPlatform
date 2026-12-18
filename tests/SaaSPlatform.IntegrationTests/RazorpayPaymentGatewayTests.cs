using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SaaSPlatform.Core.Billing;
using SaaSPlatform.Infrastructure.Billing;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

/// <summary>The real HTTP call to Razorpay, against a stub that plays Razorpay's API.</summary>
public sealed class RazorpayPaymentGatewayTests
{
    private static readonly Guid TenantId = Guid.Parse("0197a3c2-0000-7000-8000-000000000001");

    private static RazorpayOptions Configured() => new() { KeyId = "rzp_test_abc", KeySecret = "secret123", ProPlanId = "plan_pro" };

    [Fact]
    public async Task It_creates_a_subscription_with_the_plan_and_basic_auth_and_returns_the_payment_link()
    {
        var stub = new StubHandler(HttpStatusCode.OK, """{"id":"sub_1","status":"created","short_url":"https://rzp.io/i/abc"}""");
        var gateway = Build(stub, Configured());

        var result = await gateway.CreateProSubscriptionAsync(TenantId, CancellationToken.None);

        result.ShouldBe(new SubscriptionCheckout("sub_1", "https://rzp.io/i/abc"));
        stub.Method.ShouldBe(HttpMethod.Post);
        stub.Uri!.ToString().ShouldBe("https://api.razorpay.test/v1/subscriptions");
        stub.Authorization.ShouldBe("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("rzp_test_abc:secret123")));
        using var json = JsonDocument.Parse(stub.Body!);
        json.RootElement.GetProperty("plan_id").GetString().ShouldBe("plan_pro");
        json.RootElement.GetProperty("total_count").GetInt32().ShouldBe(120);
        json.RootElement.GetProperty("notes").GetProperty("tenant_id").GetGuid().ShouldBe(TenantId);
    }

    [Fact]
    public async Task It_throws_when_Razorpay_refuses()
    {
        var gateway = Build(new StubHandler(HttpStatusCode.BadRequest, """{"error":{"description":"The api key provided is invalid"}}"""), Configured());

        await Should.ThrowAsync<HttpRequestException>(() => gateway.CreateProSubscriptionAsync(TenantId, CancellationToken.None));
    }

    [Fact]
    public async Task It_throws_when_the_answer_has_no_payment_link()
    {
        var gateway = Build(new StubHandler(HttpStatusCode.OK, """{"id":"sub_1"}"""), Configured());

        await Should.ThrowAsync<Exception>(() => gateway.CreateProSubscriptionAsync(TenantId, CancellationToken.None));
    }

    [Theory]
    [InlineData("", "secret", "plan_pro")]
    [InlineData("rzp_test_abc", "", "plan_pro")]
    [InlineData("rzp_test_abc", "secret", "")]
    public async Task It_refuses_to_call_Razorpay_before_it_is_configured(string keyId, string keySecret, string planId)
    {
        var stub = new StubHandler(HttpStatusCode.OK, "{}");
        var gateway = Build(stub, new RazorpayOptions { KeyId = keyId, KeySecret = keySecret, ProPlanId = planId });

        await Should.ThrowAsync<BillingNotConfiguredException>(() => gateway.CreateProSubscriptionAsync(TenantId, CancellationToken.None));
        stub.Uri.ShouldBeNull(); // no request was made
    }

    private static RazorpayPaymentGateway Build(StubHandler stub, RazorpayOptions options) =>
        new(new HttpClient(stub) { BaseAddress = new Uri("https://api.razorpay.test/v1/") }, Options.Create(options));

    private sealed class StubHandler(HttpStatusCode status, string answer) : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }

        public Uri? Uri { get; private set; }

        public string? Authorization { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Method = request.Method;
            Uri = request.RequestUri;
            Authorization = request.Headers.Authorization?.ToString();
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
