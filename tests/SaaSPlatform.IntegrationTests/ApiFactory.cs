using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using SaaSPlatform.Core.Billing;
using SaaSPlatform.Core.Notifications;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Core.Usage;
using SaaSPlatform.Infrastructure.Usage;
using SaaSPlatform.Infrastructure.Data;

namespace SaaSPlatform.IntegrationTests;

/// <summary>
/// Starts the real API in memory, with SQL Server swapped for an in-memory SQLite database.
/// SQLite is used instead of EF Core's InMemory provider because it is a real relational database:
/// it enforces foreign keys, unique indexes and transactions, so those rules are actually tested.
/// Emails go to a fake sender, and the clock can be moved forward to test expiry.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string Password = "Test_Passw0rd!";
    public const string WebhookSecret = "whsec-for-integration-tests";

    // An in-memory SQLite database lives only as long as its connection is open, so keep one open for the test.
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public const string AdminEmail = "platform@owner.test";

    private readonly Dictionary<string, string> _settings = new()
    {
        // High by default so ordinary tests never hit the limit. The rate limit tests lower these.
        ["RateLimiting:FreePerMinute"] = "100000",
        ["RateLimiting:ProPerMinute"] = "100000",
        ["RateLimiting:AnonymousPerMinute"] = "100000",
        ["DemoData:Enabled"] = "false", // appsettings.Development.json turns it on; most tests want an empty database
    };

    /// <summary>The ASP.NET Core environment the API starts in.</summary>
    public string EnvironmentName { get; init; } = "Development";

    public ApiFactory()
    {
    }

    /// <summary>Starts the API with some settings changed, for example <c>("RateLimiting:FreePerMinute", "3")</c>.</summary>
    public ApiFactory(params (string Key, string Value)[] settings)
    {
        foreach (var (key, value) in settings)
        {
            _settings[key] = value;
        }
    }

    /// <summary>Every email the API tried to send.</summary>
    public FakeNotificationSender Emails { get; } = new();

    /// <summary>Stands in for Razorpay when a checkout is started.</summary>
    public FakePaymentGateway Payments { get; } = new();

    /// <summary>Every log event the API wrote, so tests can check what was logged and with which properties.</summary>
    public CapturingLogSink Logs { get; } = new();

    /// <summary>The live API-call counter. Tests can make it fail, like Redis being down.</summary>
    public SwitchableUsageCounter UsageCounter { get; private set; } = null!;

    /// <summary>Starts at the real time, because tokens are checked against the real clock. Tests move it forward only after logging in.</summary>
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        _connection.Open();
        builder.UseEnvironment(EnvironmentName);

        builder.UseSetting("Jwt:SigningKey", "integration-tests-signing-key-0123456789abcdef");
        builder.UseSetting("Razorpay:WebhookSecret", WebhookSecret);
        builder.UseSetting("Platform:AdminEmails:0", AdminEmail);
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.UseSetting("Hangfire:Enabled", "false"); // Hangfire needs SQL Server. Jobs are called directly in the tests.
        builder.UseSetting("ConnectionStrings:Redis", ""); // empty means the in-memory counter

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection));

            services.RemoveAll<INotificationSender>();
            services.AddSingleton<INotificationSender>(Emails);
            services.RemoveAll<IPaymentGateway>();
            services.AddSingleton<IPaymentGateway>(Payments);
            services.AddSingleton<Serilog.Core.ILogEventSink>(Logs); // Serilog picks this up through ReadFrom.Services
            services.RemoveAll<IUsageCounter>();
            services.AddSingleton<IUsageCounter>(sp => UsageCounter = new SwitchableUsageCounter(sp.GetRequiredService<InMemoryUsageCounter>()));
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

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

    /// <summary>Signs up a new organisation and returns a client logged in as its Owner.</summary>
    public async Task<HttpClient> SignUpAndLoginAsync(string organisationName, string email)
    {
        (await SignUpAsync(organisationName, email)).EnsureSuccessStatusCode();
        return await CreateClientForAsync(email);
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

    /// <summary>The whole invitation flow: invite, read the code from the email, accept, log in. Returns the new user's client.</summary>
    public async Task<HttpClient> AddUserAsync(HttpClient inviter, string email, string role)
    {
        ArgumentNullException.ThrowIfNull(inviter);

        (await inviter.PostAsJsonAsync("/api/invitations", new { email, role })).EnsureSuccessStatusCode();
        var code = FakeNotificationSender.TokenIn(Emails.Sent.Last(m => m.Recipient == email));

        using var anonymous = CreateClient();
        (await anonymous.PostAsJsonAsync("/api/auth/accept-invite", new { token = code, password = Password })).EnsureSuccessStatusCode();
        return await CreateClientForAsync(email);
    }

    /// <summary>Puts a tenant on the Pro plan directly, as if it had paid. Payments themselves are tested in BillingTests.</summary>
    public async Task UpgradeToProAsync(string tenantName, TimeSpan? paidFor = null)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenant = await db.Tenants.SingleAsync(t => t.Name == tenantName);
        tenant.StartCheckout($"sub_test_{tenant.Id:N}");
        tenant.ActivatePro(Clock.GetUtcNow() + (paidFor ?? TimeSpan.FromDays(30)));
        await db.SaveChangesAsync();
    }

    /// <summary>Calls the webhook the way Razorpay does: the raw JSON, signed with the webhook secret.</summary>
    public async Task<HttpResponseMessage> PostWebhookAsync(string json, string eventId, string? signatureOverride = null)
    {
        var body = System.Text.Encoding.UTF8.GetBytes(json);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/billing/webhook") { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add("X-Razorpay-Signature", signatureOverride ?? WebhookSignature.Compute(body, WebhookSecret));
        if (eventId.Length > 0)
        {
            request.Headers.Add("X-Razorpay-Event-Id", eventId);
        }

        using var client = CreateClient();
        return await client.SendAsync(request);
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
