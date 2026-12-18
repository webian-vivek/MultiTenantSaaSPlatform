using SaaSPlatform.Core.Tenants;

namespace SaaSPlatform.Core.Projects;

/// <summary>
/// A task inside a project. It carries its own TenantId, even though its project already has one,
/// so the filter works on the Tasks table directly and a task can never be read through a different path.
/// (Named TaskItem because Task clashes with System.Threading.Tasks.Task.)
/// </summary>
public class TaskItem : ITenantEntity
{
    public const int MaxTitleLength = 200;

    public Guid Id { get; set; }

    /// <summary>Filled in automatically on save. Never set it from request data.</summary>
    public Guid TenantId { get; set; }

    public Guid ProjectId { get; set; }

    public Project? Project { get; set; }

    public string Title { get; set; } = string.Empty;

    public TaskStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
