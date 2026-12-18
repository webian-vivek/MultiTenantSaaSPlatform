using System.Text;
using SaaSPlatform.Core.Billing;
using Shouldly;

namespace SaaSPlatform.UnitTests.Billing;

public class WebhookSignatureTests
{
    private const string Secret = "my-webhook-secret";
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("""{"event":"subscription.charged"}""");

    [Fact]
    public void The_signature_made_with_the_secret_is_valid()
    {
        var signature = WebhookSignature.Compute(Body, Secret);

        WebhookSignature.IsValid(Body, signature, Secret).ShouldBeTrue();
    }

    [Fact]
    public void It_matches_a_value_worked_out_with_openssl()
    {
        // printf '%s' '{"event":"subscription.charged"}' | openssl dgst -sha256 -hmac my-webhook-secret
        WebhookSignature.Compute(Body, Secret).ShouldBe("d4d22add71b7a57878ac9c71c9d97dd28e56d78eb3d04eceacdcf64ebd14f44f");
    }

    [Fact]
    public void Hex_in_upper_case_is_accepted()
    {
        WebhookSignature.IsValid(Body, WebhookSignature.Compute(Body, Secret).ToUpperInvariant(), Secret).ShouldBeTrue();
    }

    [Fact]
    public void A_changed_body_is_rejected()
    {
        var signature = WebhookSignature.Compute(Body, Secret);
        var tampered = Encoding.UTF8.GetBytes("""{"event":"subscription.charged","extra":true}""");

        WebhookSignature.IsValid(tampered, signature, Secret).ShouldBeFalse();
    }

    [Fact]
    public void A_different_secret_is_rejected()
    {
        var signature = WebhookSignature.Compute(Body, "someone-elses-secret");

        WebhookSignature.IsValid(Body, signature, Secret).ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not hex at all")]
    [InlineData("abc")] // odd length
    [InlineData("00")] // valid hex, wrong signature
    public void Missing_or_malformed_signatures_are_rejected_without_throwing(string? header)
    {
        WebhookSignature.IsValid(Body, header, Secret).ShouldBeFalse();
    }
}
