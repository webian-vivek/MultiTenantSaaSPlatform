namespace SaaSPlatform.Core;

/// <summary>The three roles inside a tenant. Constants, so a typo is a compile error instead of a silent 403.</summary>
public static class Roles
{
    /// <summary>Created the organisation. Can do everything, including billing.</summary>
    public const string Owner = "Owner";

    /// <summary>Manages users and projects, but not billing.</summary>
    public const string Admin = "Admin";

    /// <summary>Works on projects and tasks.</summary>
    public const string Member = "Member";

    public static readonly IReadOnlyList<string> All = [Owner, Admin, Member];
}
