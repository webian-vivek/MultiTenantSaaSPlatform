using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SaaSPlatform.Core.Projects;
using SaaSPlatform.Infrastructure.Data;
using TaskStatus = SaaSPlatform.Core.Projects.TaskStatus;

namespace SaaSPlatform.Api.Projects;

public sealed record TaskRequest([Required, StringLength(TaskItem.MaxTitleLength)] string Title, TaskStatus Status = TaskStatus.Todo);

public sealed record TaskResponse(Guid Id, Guid ProjectId, string Title, string Status, DateTimeOffset CreatedAt);

// Like the projects controller, nothing here mentions the tenant. A task in another tenant's project is simply not found.
[ApiController]
[Route("api/projects/{projectId:guid}/tasks")]
public class TasksController(AppDbContext db, TimeProvider clock) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TaskResponse>>> List(Guid projectId, CancellationToken ct)
    {
        if (!await db.Projects.AnyAsync(p => p.Id == projectId, ct))
        {
            return NotFound();
        }

        var tasks = await db.Tasks.Where(t => t.ProjectId == projectId).ToListAsync(ct);

        // Sorted here, not in SQL, because SQLite (used by the tests) can't sort a DateTimeOffset column.
        return tasks.OrderBy(t => t.CreatedAt).Select(ToResponse).ToList();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<TaskResponse>> Get(Guid projectId, Guid id, CancellationToken ct)
    {
        var task = await db.Tasks.FirstOrDefaultAsync(t => t.Id == id && t.ProjectId == projectId, ct);
        return task is null ? NotFound() : ToResponse(task);
    }

    [HttpPost]
    public async Task<ActionResult<TaskResponse>> Create(Guid projectId, TaskRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Without this check a user could attach a task to another tenant's project, if they guessed its id.
        if (!await db.Projects.AnyAsync(p => p.Id == projectId, ct))
        {
            return NotFound();
        }

        var now = clock.GetUtcNow();
        var task = new TaskItem
        {
            Id = Guid.CreateVersion7(now),
            ProjectId = projectId,
            Title = request.Title.Trim(),
            Status = request.Status,
            CreatedAt = now,
        };

        db.Tasks.Add(task);
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(Get), new { projectId, id = task.Id }, ToResponse(task));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<TaskResponse>> Update(Guid projectId, Guid id, TaskRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var task = await db.Tasks.FirstOrDefaultAsync(t => t.Id == id && t.ProjectId == projectId, ct);
        if (task is null)
        {
            return NotFound();
        }

        task.Title = request.Title.Trim();
        task.Status = request.Status;
        await db.SaveChangesAsync(ct);

        return ToResponse(task);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid projectId, Guid id, CancellationToken ct)
    {
        var task = await db.Tasks.FirstOrDefaultAsync(t => t.Id == id && t.ProjectId == projectId, ct);
        if (task is null)
        {
            return NotFound();
        }

        db.Tasks.Remove(task);
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    private static TaskResponse ToResponse(TaskItem t) => new(t.Id, t.ProjectId, t.Title, t.Status.ToString(), t.CreatedAt);
}
