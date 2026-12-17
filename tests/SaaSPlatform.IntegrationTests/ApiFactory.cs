using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SaaSPlatform.Infrastructure.Data;

namespace SaaSPlatform.IntegrationTests;

/// <summary>
/// Starts the real API in memory, with SQL Server swapped for an in-memory SQLite database.
/// SQLite is used instead of EF Core's InMemory provider because it is a real relational database:
/// it enforces foreign keys, unique indexes and transactions, so those rules are actually tested.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string Password = "Test_Passw0rd!";

    // An in-memory SQLite database lives only as long as its connection is open, so keep one open for the test.
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _connection.Open();

        builder.UseSetting("Jwt:SigningKey", "integration-tests-signing-key-0123456789abcdef");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection));

            // The migrations are written for SQL Server, so build the SQLite schema straight from the model.
            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
        });
    }

    /// <summary>Signs up a new organisation and returns the response.</summary>
    public async Task<HttpResponseMessage> SignUpAsync(string organisationName, string email, string password = Password)
    {
        using var client = CreateClient();
        return await client.PostAsJsonAsync("/api/auth/signup", new { organisationName, email, password });
    }

    /// <summary>Logs in and returns a client that sends the token on every request.</summary>
    public async Task<HttpClient> CreateClientForAsync(string email, string password = Password)
    {
        var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<LoginDto>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }

    private sealed record LoginDto(string AccessToken);
}
