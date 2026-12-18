using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaaSPlatform.Api.Auth;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Usage;

namespace SaaSPlatform.Api.Usage;

[ApiController]
[Route("api/usage")]
[Authorize(Policy = Policies.CanManageUsers)]
public class UsageController(UsageService usage, ITenantProvider tenant) : ControllerBase
{
    /// <summary>How many API calls your tenant made per day, newest first. Quiet days show 0.</summary>
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] int days = 7, CancellationToken ct = default)
    {
        if (days is < 1 or > 90)
        {
            return Problem("days must be between 1 and 90.", statusCode: StatusCodes.Status400BadRequest);
        }

        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No tenant on this request.");
        return Ok(await usage.GetRecentAsync(tenantId, days, ct));
    }
}
