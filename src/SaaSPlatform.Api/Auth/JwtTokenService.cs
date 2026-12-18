using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SaaSPlatform.Infrastructure.Identity;

namespace SaaSPlatform.Api.Auth;

/// <summary>Creates the signed token a client sends back as <c>Authorization: Bearer ...</c>.</summary>
public class JwtTokenService(IOptions<JwtOptions> options, IOptions<PlatformOptions> platform, TimeProvider clock)
{
    /// <summary>
    /// The tenant the user belongs to. Step 3 reads this claim on every request to decide which rows the user can see.
    /// It is safe to trust because the token is signed: a client can't change it without breaking the signature.
    /// </summary>
    public const string TenantIdClaim = "tenant_id";

    /// <summary>Short claim names keep the token readable. Program.cs tells the JWT handler to use them as they are.</summary>
    public const string RoleClaim = "role";

    public (string Token, DateTimeOffset ExpiresAt) CreateToken(AppUser user, IEnumerable<string> roles)
    {
        ArgumentNullException.ThrowIfNull(user);

        var settings = options.Value;
        var now = clock.GetUtcNow();
        var expiresAt = now.AddMinutes(settings.LifetimeMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new(TenantIdClaim, user.TenantId.ToString("D", CultureInfo.InvariantCulture)),
        };
        if (user.Email is { } email && platform.Value.AdminEmails.Contains(email, StringComparer.OrdinalIgnoreCase))
        {
            claims.Add(new Claim(Policies.PlatformAdminClaim, "true"));
        }

        claims.AddRange(roles.Select(role => new Claim(RoleClaim, role)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.SigningKey));
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Audience = settings.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
        });

        return (token, expiresAt);
    }
}
