using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Api.Auth;

namespace SaaSPlatform.Api.RateLimiting;

public static class RateLimitingExtensions
{
    public static IServiceCollection AddTenantRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RateLimitOptions>(configuration.GetSection(RateLimitOptions.SectionName));
        var settings = configuration.GetSection(RateLimitOptions.SectionName).Get<RateLimitOptions>() ?? new RateLimitOptions();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                return ValueTask.CompletedTask;
            };

            // One limit for the whole API. The partition key decides who shares a counter.
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var path = context.Request.Path;

                // Health checks (for the load balancer) and Razorpay's webhook must never be refused. The webhook is protected by its signature.
                if (path.StartsWithSegments("/health") || path.StartsWithSegments("/api/billing/webhook"))
                {
                    return RateLimitPartition.GetNoLimiter("exempt");
                }

                var tenantId = context.User.FindFirst(JwtTokenService.TenantIdClaim)?.Value;
                if (tenantId is not null)
                {
                    var plan = context.Items[TenantPlanMiddleware.ItemKey] as Plan? ?? Plan.Free;
                    var limit = plan == Plan.Pro ? settings.ProPerMinute : settings.FreePerMinute;

                    // The plan is part of the key, so after an upgrade the tenant gets a fresh counter with the new limit.
                    return PerMinute($"tenant:{tenantId}:{plan}", limit);
                }

                return PerMinute($"ip:{context.Connection.RemoteIpAddress}", settings.AnonymousPerMinute);
            });
        });

        return services;
    }

    private static RateLimitPartition<string> PerMinute(string key, int limit) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0, // refuse straight away instead of making the caller wait
        });
}
