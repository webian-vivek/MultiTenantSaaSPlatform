namespace SaaSPlatform.Api.Auth;

/// <summary>Names of the authorization policies. Constants, so a typo is a compile error instead of an open endpoint.</summary>
public static class Policies
{
    /// <summary>Owner or Admin: invite people, change roles, remove users.</summary>
    public const string CanManageUsers = nameof(CanManageUsers);

    /// <summary>Owner only: the subscription and payments (added in the Stripe step).</summary>
    public const string CanManageBilling = nameof(CanManageBilling);

    /// <summary>The platform owner (see PlatformOptions), for the admin endpoints.</summary>
    public const string PlatformAdmin = nameof(PlatformAdmin);

    /// <summary>The claim that marks a platform owner in the login token.</summary>
    public const string PlatformAdminClaim = "platform_admin";
}
