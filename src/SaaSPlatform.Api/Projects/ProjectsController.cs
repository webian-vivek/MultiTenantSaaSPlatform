using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SaaSPlatform.Core.Projects;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Tenants;

namespace SaaSPlatform.Api.Projects;

public sealed record ProjectRequest([Required, StringLength(Project.MaxNameLength)] string Name, [StringLength(1000)] string? Description);

public sealed record ProjectResponse(Guid Id, string Name, string? Description, DateTimeOffset CreatedAt);

// None of these methods mention the tenant. The query filter in AppDbContext does it, so a
// "not found" for another tenant's project is the same 404 as for an id that doesn't exist.
[ApiController]
[Route("api/projects")]
public class ProjectsController(AppDbContext db, PlanService plans, TimeProvider clock) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<ProjectResponse>> List(CancellationToken ct)
    {
        var projects = await db.Projects.ToListAsync(ct);

        // Sorted here, not in SQL, because SQLite (used by the tests) can't sort a DateTimeOffset column.
        // A tenant's list is small, and paging comes later.
        return projects.OrderBy(p => p.CreatedAt).Select(ToResponse).ToList();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ProjectResponse>> Get(Guid id, CancellationToken ct)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        return project is null ? NotFound() : ToResponse(project);
    }

    [HttpPost]
    public async Task<ActionResult<ProjectResponse>> Create(ProjectRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var usage = await plans.GetUsageAsync(ct);
        if (!usage.CanCreateProject)
        {
            return Problem(
                $"Your {usage.Plan} plan allows {usage.Limit.MaxProjects} projects. Upgrade to add more.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var now = clock.GetUtcNow();
        var project = new Project
        {
            Id = Guid.CreateVersion7(now),
            Name = request.Name.Trim(),
            Description = request.Description,
            CreatedAt = now,
        };

        // TenantId is not set here: SaveChanges stamps it.
        db.Projects.Add(project);
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(Get), new { id = project.Id }, ToResponse(project));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ProjectResponse>> Update(Guid id, ProjectRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null)
        {
            return NotFound();
        }

        project.Name = request.Name.Trim();
        project.Description = request.Description;
        await db.SaveChangesAsync(ct);

        return ToResponse(project);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null)
        {
            return NotFound();
        }

        db.Projects.Remove(project);
        await db.SaveChangesAsync(ct);

        return NoContent();
    }

    private static ProjectResponse ToResponse(Project p) => new(p.Id, p.Name, p.Description, p.CreatedAt);
}
