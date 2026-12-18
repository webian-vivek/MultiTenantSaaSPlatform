using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaaSPlatform.Api.Auth;
using SaaSPlatform.Infrastructure.Admin;

namespace SaaSPlatform.Api.Admin;

/// <summary>For the platform owner only (not for a tenant's Owner). See <see cref="PlatformOptions"/>.</summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = Policies.PlatformAdmin)]
public class AdminController(AdminService admin) : ControllerBase
{
    /// <summary>Every tenant with its plan, user and project counts, and calls in the last 7 days.</summary>
    [HttpGet("tenants")]
    public async Task<IActionResult> Tenants([FromQuery] int skip = 0, [FromQuery] int take = 50, CancellationToken ct = default)
    {
        if (skip < 0 || take is < 1 or > AdminService.MaxPageSize)
        {
            return Problem($"skip must be 0 or more and take between 1 and {AdminService.MaxPageSize}.", statusCode: StatusCodes.Status400BadRequest);
        }

        return Ok(await admin.ListTenantsAsync(skip, take, ct));
    }

    [HttpGet("tenants/{id:guid}")]
    public async Task<IActionResult> Tenant(Guid id, CancellationToken ct)
    {
        var tenant = await admin.GetTenantAsync(id, ct);
        return tenant is null ? NotFound() : Ok(tenant);
    }

    /// <summary>The latest payment webhook events Razorpay sent.</summary>
    [HttpGet("billing-events")]
    public async Task<IActionResult> BillingEvents([FromQuery] int take = 50, CancellationToken ct = default)
    {
        if (take is < 1 or > AdminService.MaxPageSize)
        {
            return Problem($"take must be between 1 and {AdminService.MaxPageSize}.", statusCode: StatusCodes.Status400BadRequest);
        }

        return Ok(await admin.RecentBillingEventsAsync(take, ct));
    }
}
