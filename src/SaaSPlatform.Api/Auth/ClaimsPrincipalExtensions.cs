using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;

namespace SaaSPlatform.Api.Auth;

public static class ClaimsPrincipalExtensions
{
    /// <summary>The logged-in user's id, from the token's "sub" claim.</summary>
    public static string UserId(this ClaimsPrincipal user) =>
        user.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? string.Empty;

    /// <summary>The logged-in user's role, from the token. Every user has exactly one.</summary>
    public static string Role(this ClaimsPrincipal user) =>
        user.FindFirstValue(JwtTokenService.RoleClaim) ?? string.Empty;
}
