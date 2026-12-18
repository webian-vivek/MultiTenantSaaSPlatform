using Microsoft.AspNetCore.Mvc;
using SaaSPlatform.Infrastructure.Tenants;

namespace SaaSPlatform.Api.Tenancy;

public sealed record TenantResponse(string Plan, Usage Users, Usage Projects);

/// <summary>Used so far, and the most the plan allows. A null limit means unlimited.</summary>
public sealed record Usage(int Used, int? Limit);

[ApiController]
[Route("api/tenant")]
public class TenantController(PlanService plans) : ControllerBase
{
    /// <summary>Your plan and how much of it you have used. Users include pending invitations.</summary>
    [HttpGet]
    public async Task<TenantResponse> Get(CancellationToken ct)
    {
        var usage = await plans.GetUsageAsync(ct);
        return new TenantResponse(
            usage.Plan.ToString(),
            new Usage(usage.SeatsUsed, usage.Limit.MaxUsers),
            new Usage(usage.Projects, usage.Limit.MaxProjects));
    }
}
