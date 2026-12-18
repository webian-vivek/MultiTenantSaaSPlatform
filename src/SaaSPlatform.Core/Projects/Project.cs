using SaaSPlatform.Core.Tenants;

namespace SaaSPlatform.Core.Projects;

/// <summary>A project in a tenant's task tracker. It holds tasks.</summary>
public class Project : ITenantEntity
{
    public const int MaxNameLength = 100;

    public Guid Id { get; set; }

    /// <summary>Filled in automatically on save. Never set it from request data.</summary>
    public Guid TenantId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public List<TaskItem> Tasks { get; } = [];
}
