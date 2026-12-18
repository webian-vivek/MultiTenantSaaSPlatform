using System.Net;
using System.Net.Http.Json;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

public sealed class ProjectsApiTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _factory.SignUpAsync("Acme", "owner@acme.test");
        _client = await _factory.CreateClientForAsync("owner@acme.test");
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task A_project_can_be_created_listed_updated_and_deleted()
    {
        var created = await _client.PostAsJsonAsync("/api/projects", new { name = "Website", description = "New site" });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var project = (await created.Content.ReadFromJsonAsync<ProjectDto>())!;

        (await _client.GetFromJsonAsync<List<ProjectDto>>("/api/projects"))!.Select(p => p.Name).ShouldBe(["Website"]);

        var updated = await _client.PutAsJsonAsync($"/api/projects/{project.Id}", new { name = "Website v2" });
        (await updated.Content.ReadFromJsonAsync<ProjectDto>())!.Name.ShouldBe("Website v2");

        (await _client.DeleteAsync($"/api/projects/{project.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await _client.GetAsync($"/api/projects/{project.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_project_needs_a_name()
    {
        var response = await _client.PostAsJsonAsync("/api/projects", new { name = "" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_task_can_be_created_moved_through_its_statuses_and_deleted()
    {
        var project = (await (await _client.PostAsJsonAsync("/api/projects", new { name = "Website" })).Content.ReadFromJsonAsync<ProjectDto>())!;
        var tasksUrl = $"/api/projects/{project.Id}/tasks";

        var created = await _client.PostAsJsonAsync(tasksUrl, new { title = "Design homepage" });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var task = (await created.Content.ReadFromJsonAsync<TaskDto>())!;
        task.Status.ShouldBe("Todo");

        var updated = await _client.PutAsJsonAsync($"{tasksUrl}/{task.Id}", new { title = "Design homepage", status = "Done" });
        (await updated.Content.ReadFromJsonAsync<TaskDto>())!.Status.ShouldBe("Done");

        (await _client.GetFromJsonAsync<List<TaskDto>>(tasksUrl))!.Count.ShouldBe(1);
        (await _client.DeleteAsync($"{tasksUrl}/{task.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await _client.GetFromJsonAsync<List<TaskDto>>(tasksUrl))!.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_task_for_a_project_that_does_not_exist_returns_404()
    {
        var response = await _client.PostAsJsonAsync($"/api/projects/{Guid.NewGuid()}/tasks", new { title = "Lost" });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private sealed record ProjectDto(Guid Id, string Name);

    private sealed record TaskDto(Guid Id, string Title, string Status);
}
