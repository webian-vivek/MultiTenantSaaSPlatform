using SaaSPlatform.Api.Auth;
using Serilog.Context;

namespace SaaSPlatform.Api.Observability;

/// <summary>After login is checked, puts the tenant and user ids on every log line of the request, so logs can be filtered per tenant.</summary>
public class TenantLogContextMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var tenantId = context.User.FindFirst(JwtTokenService.TenantIdClaim)?.Value;
        if (tenantId is null)
        {
            await next(context);
            return;
        }

        using (LogContext.PushProperty("TenantId", tenantId))
        using (LogContext.PushProperty("UserId", context.User.UserId()))
        {
            await next(context);
        }
    }
}
