using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace SaaSPlatform.Core.Tenants;

/// <summary>
/// The secret code in an invitation email. Only its hash is stored, like a password,
/// so someone who reads the database can't use a pending invitation.
/// </summary>
public static class InviteTokens
{
    /// <summary>A new random code (256 bits, URL-safe) and its hash.</summary>
    public static (string Token, string Hash) Create()
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        return (token, Hash(token));
    }

    /// <summary>
    /// SHA-256 is enough here, unlike for passwords, because the code is 256 random bits:
    /// there is nothing to guess, so a slow hash would only add cost.
    /// </summary>
    public static string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}
