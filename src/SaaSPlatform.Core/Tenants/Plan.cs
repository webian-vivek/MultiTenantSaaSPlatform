namespace SaaSPlatform.Core.Tenants;

/// <summary>
/// The subscription plan. Stored as text, so the database stays readable.
/// The limits for each plan (users, projects) arrive with plan limits in a later step.
/// </summary>
public enum Plan
{
    Free,
    Pro,
}
