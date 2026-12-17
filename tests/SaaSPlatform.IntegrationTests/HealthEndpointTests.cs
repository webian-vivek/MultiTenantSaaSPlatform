using System.Net;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

// Starts the real API in memory and calls it over HTTP, so this proves the app boots and routes requests.
public sealed class HealthEndpointTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Live_health_check_returns_200_without_a_token()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync(new Uri("/health/live", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe("Healthy");
    }
}
