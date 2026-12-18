namespace SaaSPlatform.Core.Tenants;

/// <summary>
/// An invitation for one email address to join a tenant with a given role. Tenant-owned, so it is filtered like projects.
/// The one exception is accepting it: the person has no token with a tenant yet, so that lookup is done by token hash.
/// </summary>
public class Invitation : ITenantEntity
{
    public const int ValidDays = 7;

    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    /// <summary>Stored in lower case, so "Ravi@Acme.test" and "ravi@acme.test" are the same invitation.</summary>
    public string Email { get; set; } = string.Empty;

    public string Role { get; set; } = string.Empty;

    /// <summary>SHA-256 of the code sent by email. The code itself is never stored.</summary>
    public string TokenHash { get; set; } = string.Empty;

    public string InvitedByUserId { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? AcceptedAt { get; set; }

    /// <summary>Waiting to be accepted: not used yet and not expired.</summary>
    public bool IsPending(DateTimeOffset now) => AcceptedAt is null && ExpiresAt > now;
}
