using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SaaSPlatform.Core.Projects;
using SaaSPlatform.Infrastructure.Data;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

/// <summary>
/// The proof that tenants cannot see each other's data. Tenant A and tenant B each sign up and log in,
/// then B tries every way to reach A's project and tasks. Every attempt must look like "not found".
/// </summary>
public sealed class TenantIsolationTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();
    private HttpClient _tenantA = null!;
    private HttpClient _tenantB = null!;
    private Guid _projectOfA;
    private Guid _taskOfA;

    public async Task InitializeAsync()
    {
        await _factory.SignUpAsync("Tenant A", "owner@a.test");
        await _factory.SignUpAsync("Tenant B", "owner@b.test");
        _tenantA = await _factory.CreateClientForAsync("owner@a.test");
        _tenantB = await _factory.CreateClientForAsync("owner@b.test");

        var project = await _tenantA.PostAsJsonAsync("/api/projects", new { name = "A's secret project", description = "private" });
        _projectOfA = (await project.Content.ReadFromJsonAsync<IdDto>())!.Id;

        var task = await _tenantA.PostAsJsonAsync($"/api/projects/{_projectOfA}/tasks", new { title = "A's secret task" });
        _taskOfA = (await task.Content.ReadFromJsonAsync<IdDto>())!.Id;
    }

    public async Task DisposeAsync()
    {
        _tenantA.Dispose();
        _tenantB.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Tenant_A_can_read_its_own_project_and_task()
    {
        (await _tenantA.GetAsync($"/api/projects/{_projectOfA}")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await _tenantA.GetAsync($"/api/projects/{_projectOfA}/tasks/{_taskOfA}")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tenant_B_cannot_read_tenant_As_project_by_id()
    {
        var response = await _tenantB.GetAsync($"/api/projects/{_projectOfA}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tenant_B_does_not_see_tenant_As_project_in_its_list()
    {
        var projects = await _tenantB.GetFromJsonAsync<List<IdDto>>("/api/projects");

        projects.ShouldBeEmpty();
    }

    [Fact]
    public async Task Tenant_B_cannot_read_tenant_As_task()
    {
        // Even with the right project id and the right task id.
        (await _tenantB.GetAsync($"/api/projects/{_projectOfA}/tasks/{_taskOfA}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await _tenantB.GetAsync($"/api/projects/{_projectOfA}/tasks")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tenant_B_cannot_add_a_task_to_tenant_As_project()
    {
        var response = await _tenantB.PostAsJsonAsync($"/api/projects/{_projectOfA}/tasks", new { title = "sneaky" });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Tenant_B_cannot_change_or_delete_tenant_As_data()
    {
        (await _tenantB.PutAsJsonAsync($"/api/projects/{_projectOfA}", new { name = "hijacked" })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await _tenantB.PutAsJsonAsync($"/api/projects/{_projectOfA}/tasks/{_taskOfA}", new { title = "hijacked" })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await _tenantB.DeleteAsync($"/api/projects/{_projectOfA}/tasks/{_taskOfA}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await _tenantB.DeleteAsync($"/api/projects/{_projectOfA}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Nothing changed for tenant A.
        var project = await _tenantA.GetFromJsonAsync<ProjectDto>($"/api/projects/{_projectOfA}");
        project!.Name.ShouldBe("A's secret project");
        (await _tenantA.GetAsync($"/api/projects/{_projectOfA}/tasks/{_taskOfA}")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Calls_without_a_token_return_401()
    {
        using var anonymous = _factory.CreateClient();

        (await anonymous.GetAsync(new Uri("/api/projects", UriKind.Relative))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task New_rows_are_stamped_with_the_creators_tenant_even_if_the_client_sends_another()
    {
        var tenantAId = (await _tenantA.GetFromJsonAsync<MeDto>("/api/auth/me"))!.TenantId;
        var tenantBId = (await _tenantB.GetFromJsonAsync<MeDto>("/api/auth/me"))!.TenantId;

        // The request tries to choose the tenant. The API has no such field, so it is ignored.
        var response = await _tenantB.PostAsJsonAsync("/api/projects", new { name = "B's project", tenantId = tenantAId });
        var created = (await response.Content.ReadFromJsonAsync<IdDto>())!.Id;

        // Read the table directly, bypassing the filter, to see what was really stored.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await db.Projects.IgnoreQueryFilters().SingleAsync(p => p.Id == created);
        stored.TenantId.ToString().ShouldBe(tenantBId);
    }

    [Fact]
    public async Task Saving_a_tenant_row_with_no_current_tenant_is_refused()
    {
        // Outside a request there is no tenant, so there is no safe place to put the row.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Projects.Add(new Project { Id = Guid.NewGuid(), Name = "orphan" });

        await Should.ThrowAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task With_no_current_tenant_queries_return_nothing()
    {
        // The filter matches nothing without a tenant, so a missing tenant can never leak data.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        (await db.Projects.CountAsync()).ShouldBe(0);
        (await db.Projects.IgnoreQueryFilters().CountAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task Deleting_a_project_deletes_its_tasks()
    {
        (await _tenantA.DeleteAsync($"/api/projects/{_projectOfA}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Tasks.IgnoreQueryFilters().CountAsync()).ShouldBe(0);
    }

    private sealed record IdDto(Guid Id);

    private sealed record ProjectDto(Guid Id, string Name);

    private sealed record MeDto(string TenantId);
}
