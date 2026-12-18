namespace SaaSPlatform.Core.Tenants;

public enum RoleRuleResult
{
    Allowed,
    UnknownRole,

    /// <summary>Admins can manage Members and other Admins, but only an Owner can touch an Owner.</summary>
    OnlyOwnerCanManageOwners,

    /// <summary>Every tenant must keep at least one Owner, or nobody could manage billing.</summary>
    LastOwner,
}

/// <summary>The rules for who may change whose role. Pure functions, so they are easy to unit test.</summary>
public static class RoleRules
{
    public static RoleRuleResult CanChangeRole(string actorRole, string currentRole, string newRole, int ownerCount)
    {
        if (!Roles.All.Contains(newRole))
        {
            return RoleRuleResult.UnknownRole;
        }

        if (actorRole != Roles.Owner && (currentRole == Roles.Owner || newRole == Roles.Owner))
        {
            return RoleRuleResult.OnlyOwnerCanManageOwners;
        }

        if (currentRole == Roles.Owner && newRole != Roles.Owner && ownerCount <= 1)
        {
            return RoleRuleResult.LastOwner;
        }

        return RoleRuleResult.Allowed;
    }

    public static RoleRuleResult CanRemove(string actorRole, string targetRole, int ownerCount)
    {
        if (actorRole != Roles.Owner && targetRole == Roles.Owner)
        {
            return RoleRuleResult.OnlyOwnerCanManageOwners;
        }

        if (targetRole == Roles.Owner && ownerCount <= 1)
        {
            return RoleRuleResult.LastOwner;
        }

        return RoleRuleResult.Allowed;
    }

    public static RoleRuleResult CanInvite(string actorRole, string role)
    {
        if (!Roles.All.Contains(role))
        {
            return RoleRuleResult.UnknownRole;
        }

        return role == Roles.Owner && actorRole != Roles.Owner
            ? RoleRuleResult.OnlyOwnerCanManageOwners
            : RoleRuleResult.Allowed;
    }
}
