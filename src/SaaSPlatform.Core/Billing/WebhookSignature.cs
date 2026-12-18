using System.Security.Cryptography;
using System.Text;

namespace SaaSPlatform.Core.Billing;

/// <summary>
/// Checks that a webhook really comes from the payment provider. Razorpay sends the HMAC-SHA256 of the raw request body,
/// written in hex, in the X-Razorpay-Signature header. The key is the webhook secret that only we and Razorpay know,
/// so nobody else can produce a valid signature for a made-up "payment received" message.
/// </summary>
public static class WebhookSignature
{
    public static string Compute(byte[] body, string secret)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentException.ThrowIfNullOrEmpty(secret);

        return Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));
    }

    public static bool IsValid(byte[] body, string? signatureHeader, string secret)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentException.ThrowIfNullOrEmpty(secret);

        if (string.IsNullOrWhiteSpace(signatureHeader))
        {
            return false;
        }

        byte[] given;
        try
        {
            given = Convert.FromHexString(signatureHeader.Trim());
        }
        catch (FormatException)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body);

        // Constant-time comparison: it takes the same time however many leading bytes match,
        // so an attacker can't guess the signature one byte at a time by measuring response times.
        return CryptographicOperations.FixedTimeEquals(given, expected);
    }
}
