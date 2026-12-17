using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;

namespace SaaSPlatform.IntegrationTests;

// Starts the real API in memory and calls it over HTTP, so this proves the app boots and routes requests.
public class HealthEndpointTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Live_health_check_returns_200()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync(new Uri("/health/live", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe("Healthy");
    }
}
