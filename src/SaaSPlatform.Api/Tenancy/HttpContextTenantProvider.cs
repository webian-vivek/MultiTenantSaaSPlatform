using SaaSPlatform.Api.Auth;
using SaaSPlatform.Core.Tenants;

namespace SaaSPlatform.Api.Tenancy;

/// <summary>
/// Reads the tenant from the <c>tenant_id</c> claim of the current request's token.
/// The token is signed at login, so the client can't swap in another tenant's id without breaking the signature.
/// </summary>
public class HttpContextTenantProvider(IHttpContextAccessor accessor) : ITenantProvider
{
    public Guid? TenantId =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirst(JwtTokenService.TenantIdClaim)?.Value, out var id) ? id : null;
}
