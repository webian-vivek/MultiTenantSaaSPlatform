namespace SaaSPlatform.Core.Tenants;

/// <summary>What a plan allows. A null limit means unlimited.</summary>
public sealed record PlanLimit(int? MaxUsers, int? MaxProjects);

public static class PlanLimits
{
    public static PlanLimit For(Plan plan) => plan switch
    {
        Plan.Free => new PlanLimit(MaxUsers: 3, MaxProjects: 5),
        Plan.Pro => new PlanLimit(MaxUsers: 25, MaxProjects: null),
        _ => throw new ArgumentOutOfRangeException(nameof(plan), plan, "Unknown plan."),
    };
}

/// <summary>
/// How much of its plan a tenant has used. Pending invitations count as users ("seats"),
/// so a tenant can't send more invitations than it has room for and then go over the limit when they are accepted.
/// </summary>
public sealed record TenantUsage(Plan Plan, int Users, int PendingInvitations, int Projects)
{
    public PlanLimit Limit => PlanLimits.For(Plan);

    public int SeatsUsed => Users + PendingInvitations;

    public bool CanAddUser => Limit.MaxUsers is not { } max || SeatsUsed < max;

    public bool CanCreateProject => Limit.MaxProjects is not { } max || Projects < max;
}
