using Microsoft.AspNetCore.Identity;
using SaaSPlatform.Core.Tenants;

namespace SaaSPlatform.Infrastructure.Identity;

/// <summary>
/// A login account. ASP.NET Core Identity handles the password hash, lockout and roles.
/// Every user belongs to exactly one tenant, and that tenant's Id goes into the JWT at login.
/// </summary>
public class AppUser : IdentityUser
{
    public Guid TenantId { get; set; }

    public Tenant? Tenant { get; set; }
}
