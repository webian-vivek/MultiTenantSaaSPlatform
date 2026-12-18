using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SaaSPlatform.Core;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Identity;

namespace SaaSPlatform.Infrastructure.Tenants;

public sealed record TenantUser(string Id, string Email, string Role);

public enum UserChangeStatus
{
    Done,
    NotFound,
    UnknownRole,
    OnlyOwnerCanManageOwners,
    LastOwner,
}

/// <summary>
/// Lists, re-roles and removes the users of the current tenant.
///
/// AppUser is the one tenant-owned table WITHOUT a query filter, because login, sign-up and accepting an invitation
/// must find users before any tenant is known. So every query here names the tenant itself, and the tests check
/// that another tenant's users are "not found".
/// </summary>
public class TenantUserService(AppDbContext db, UserManager<AppUser> users, ITenantProvider tenantProvider)
{
    private Guid TenantId => tenantProvider.TenantId ?? throw new InvalidOperationException("There is no current tenant.");

    public async Task<IReadOnlyList<TenantUser>> ListAsync(CancellationToken ct = default)
    {
        var tenantId = TenantId;

        // Each user has exactly one role.
        return await (
            from u in db.Users
            where u.TenantId == tenantId
            join ur in db.UserRoles on u.Id equals ur.UserId
            join r in db.Roles on ur.RoleId equals r.Id
            orderby u.Email
            select new TenantUser(u.Id, u.Email!, r.Name!)).ToListAsync(ct);
    }

    public async Task<UserChangeStatus> ChangeRoleAsync(string actorRole, string userId, string newRole)
    {
        var target = await FindInTenantAsync(userId);
        if (target is null)
        {
            return UserChangeStatus.NotFound;
        }

        var currentRole = (await users.GetRolesAsync(target)).Single();
        var result = RoleRules.CanChangeRole(actorRole, currentRole, newRole, await CountOwnersAsync());
        if (result != RoleRuleResult.Allowed)
        {
            return Map(result);
        }

        if (currentRole != newRole)
        {
            await users.RemoveFromRoleAsync(target, currentRole);
            await users.AddToRoleAsync(target, newRole);
        }

        return UserChangeStatus.Done;
    }

    public async Task<UserChangeStatus> RemoveAsync(string actorRole, string userId)
    {
        var target = await FindInTenantAsync(userId);
        if (target is null)
        {
            return UserChangeStatus.NotFound;
        }

        var currentRole = (await users.GetRolesAsync(target)).Single();
        var result = RoleRules.CanRemove(actorRole, currentRole, await CountOwnersAsync());
        if (result != RoleRuleResult.Allowed)
        {
            return Map(result);
        }

        await users.DeleteAsync(target);
        return UserChangeStatus.Done;
    }

    private Task<AppUser?> FindInTenantAsync(string userId)
    {
        var tenantId = TenantId;
        return db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.TenantId == tenantId);
    }

    private async Task<int> CountOwnersAsync()
    {
        var tenantId = TenantId;
        return await (
            from u in db.Users
            where u.TenantId == tenantId
            join ur in db.UserRoles on u.Id equals ur.UserId
            join r in db.Roles on ur.RoleId equals r.Id
            where r.Name == Roles.Owner
            select u.Id).CountAsync();
    }

    private static UserChangeStatus Map(RoleRuleResult result) => result switch
    {
        RoleRuleResult.UnknownRole => UserChangeStatus.UnknownRole,
        RoleRuleResult.OnlyOwnerCanManageOwners => UserChangeStatus.OnlyOwnerCanManageOwners,
        _ => UserChangeStatus.LastOwner,
    };
}
