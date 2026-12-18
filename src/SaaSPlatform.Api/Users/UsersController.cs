using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaaSPlatform.Api.Auth;
using SaaSPlatform.Infrastructure.Tenants;

namespace SaaSPlatform.Api.Users;

public sealed record ChangeRoleRequest([Required] string Role);

[ApiController]
[Route("api/users")]
[Authorize(Policy = Policies.CanManageUsers)]
public class UsersController(TenantUserService tenantUsers) : ControllerBase
{
    /// <summary>The users of your tenant, with their roles.</summary>
    [HttpGet]
    public async Task<IReadOnlyList<TenantUser>> List(CancellationToken ct) => await tenantUsers.ListAsync(ct);

    /// <summary>Changes a user's role. Only an Owner can grant or take away the Owner role, and the last Owner can't be demoted.</summary>
    [HttpPut("{id}/role")]
    public async Task<IActionResult> ChangeRole(string id, ChangeRoleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ToResult(await tenantUsers.ChangeRoleAsync(User.Role(), id, request.Role));
    }

    /// <summary>Removes a user. Their token keeps working until it expires (60 minutes), because tokens are not revoked.</summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> Remove(string id) =>
        ToResult(await tenantUsers.RemoveAsync(User.Role(), id));

    private IActionResult ToResult(UserChangeStatus status) => status switch
    {
        UserChangeStatus.Done => NoContent(),
        UserChangeStatus.NotFound => NotFound(),
        UserChangeStatus.UnknownRole => Problem("Unknown role.", statusCode: StatusCodes.Status400BadRequest),
        UserChangeStatus.OnlyOwnerCanManageOwners => Problem("Only an Owner can change or remove an Owner.", statusCode: StatusCodes.Status403Forbidden),
        _ => Problem("A tenant must keep at least one Owner.", statusCode: StatusCodes.Status409Conflict),
    };
}
