using SaaSPlatform.Core;
using SaaSPlatform.Core.Tenants;
using Shouldly;

namespace SaaSPlatform.UnitTests.Tenants;

public class RoleRulesTests
{
    [Theory]
    [InlineData(Roles.Owner, Roles.Member, Roles.Admin, 1, RoleRuleResult.Allowed)]
    [InlineData(Roles.Admin, Roles.Member, Roles.Admin, 1, RoleRuleResult.Allowed)]
    [InlineData(Roles.Admin, Roles.Admin, Roles.Member, 1, RoleRuleResult.Allowed)]
    [InlineData(Roles.Owner, Roles.Member, "Wizard", 1, RoleRuleResult.UnknownRole)]
    [InlineData(Roles.Admin, Roles.Member, Roles.Owner, 1, RoleRuleResult.OnlyOwnerCanManageOwners)] // an Admin can't make an Owner
    [InlineData(Roles.Admin, Roles.Owner, Roles.Member, 2, RoleRuleResult.OnlyOwnerCanManageOwners)] // or demote one
    [InlineData(Roles.Owner, Roles.Owner, Roles.Admin, 1, RoleRuleResult.LastOwner)]
    [InlineData(Roles.Owner, Roles.Owner, Roles.Admin, 2, RoleRuleResult.Allowed)]
    [InlineData(Roles.Owner, Roles.Member, Roles.Owner, 1, RoleRuleResult.Allowed)]
    public void Changing_a_role(string actor, string current, string newRole, int owners, RoleRuleResult expected)
    {
        RoleRules.CanChangeRole(actor, current, newRole, owners).ShouldBe(expected);
    }

    [Theory]
    [InlineData(Roles.Owner, Roles.Member, 1, RoleRuleResult.Allowed)]
    [InlineData(Roles.Admin, Roles.Member, 1, RoleRuleResult.Allowed)]
    [InlineData(Roles.Admin, Roles.Owner, 2, RoleRuleResult.OnlyOwnerCanManageOwners)]
    [InlineData(Roles.Owner, Roles.Owner, 1, RoleRuleResult.LastOwner)]
    [InlineData(Roles.Owner, Roles.Owner, 2, RoleRuleResult.Allowed)]
    public void Removing_a_user(string actor, string target, int owners, RoleRuleResult expected)
    {
        RoleRules.CanRemove(actor, target, owners).ShouldBe(expected);
    }

    [Theory]
    [InlineData(Roles.Owner, Roles.Owner, RoleRuleResult.Allowed)]
    [InlineData(Roles.Owner, Roles.Admin, RoleRuleResult.Allowed)]
    [InlineData(Roles.Admin, Roles.Member, RoleRuleResult.Allowed)]
    [InlineData(Roles.Admin, Roles.Owner, RoleRuleResult.OnlyOwnerCanManageOwners)]
    [InlineData(Roles.Admin, "Wizard", RoleRuleResult.UnknownRole)]
    public void Inviting(string actor, string role, RoleRuleResult expected)
    {
        RoleRules.CanInvite(actor, role).ShouldBe(expected);
    }
}
