namespace SaaSPlatform.Core.Tenants;

/// <summary>
/// Marks data that belongs to one tenant. The database context adds a filter for every class that implements this,
/// and fills in <see cref="TenantId"/> when a new row is saved. A new tenant-owned class only has to implement this
/// interface (and be listed in AppDbContext) to be protected.
/// </summary>
public interface ITenantEntity
{
    Guid TenantId { get; set; }
}
