namespace SaaSPlatform.Core.Tenants;

/// <summary>Answers "which tenant is making this request?". The API reads it from the token.</summary>
public interface ITenantProvider
{
    /// <summary>The current tenant, or null when there is none (for example during sign-up or a background job).</summary>
    Guid? TenantId { get; }
}
