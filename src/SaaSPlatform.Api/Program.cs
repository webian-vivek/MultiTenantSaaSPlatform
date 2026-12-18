using Hangfire;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using SaaSPlatform.Api.Observability;
using Serilog;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SaaSPlatform.Api.Auth;
using SaaSPlatform.Api.RateLimiting;
using SaaSPlatform.Api.Tenancy;
using SaaSPlatform.Core;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Demo;
using SaaSPlatform.Infrastructure.Identity;
using SaaSPlatform.Infrastructure.Jobs;

// Until the host is built (and can read appsettings), log to the console so a startup failure is still visible.
Log.Logger = new LoggerConfiguration().WriteTo.Console(formatProvider: System.Globalization.CultureInfo.InvariantCulture).CreateBootstrapLogger();

var builder = WebApplication.CreateBuilder(args);

// Serilog replaces the default logger. Levels and the output format come from the "Serilog" section of appsettings,
// so they can be changed per environment without a rebuild.
// preserveStaticLogger: the integration tests start many hosts in one process, and each would otherwise try to
// freeze the one shared bootstrap logger and fail.
builder.Host.UseSerilog(
    (context, services, logger) => logger
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services) // picks up any ILogEventSink registered in DI (the tests use this)
        .Enrich.FromLogContext(),
    preserveStaticLogger: true);

// Enums travel as text ("Done"), not numbers, so requests and responses are readable.
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
// Error responses carry the correlation id, so a user can quote it and you can find the log lines.
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    if (context.HttpContext.Items[CorrelationIdMiddleware.ItemKey] is string id)
    {
        context.ProblemDetails.Extensions["correlationId"] = id;
    }
});
// "ready" asks whether the API can do its work. "live" only asks whether the process runs, and checks nothing else,
// so a database outage makes the API "not ready" (send no traffic) without making it "not alive" (don't restart it).
var healthChecks = builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: [HealthCheckResponse.ReadyTag]);
if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("Redis")))
{
    healthChecks.AddCheck<RedisHealthCheck>("redis", tags: [HealthCheckResponse.ReadyTag]);
}
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantProvider, HttpContextTenantProvider>();
builder.Services.AddInfrastructure(builder.Configuration);

// JWT authentication. Fail at startup if the signing key is missing or too short, rather than at the first login.
var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
if (Encoding.UTF8.GetByteCount(jwt.SigningKey) < 32)
{
    throw new InvalidOperationException("Jwt:SigningKey must be at least 32 characters. Set it with user-secrets or an environment variable.");
}

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.Configure<PlatformOptions>(builder.Configuration.GetSection(PlatformOptions.SectionName));
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddTenantRateLimiting(builder.Configuration);
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // Keep claim names exactly as written in the token ("sub", "role", "tenant_id") instead of renaming them to long URIs.
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            NameClaimType = JwtRegisteredClaimNames.Sub,
            RoleClaimType = JwtTokenService.RoleClaim,
            ClockSkew = TimeSpan.FromMinutes(1),
        };
    });

// Secure by default: every endpoint needs a logged-in user unless it says [AllowAnonymous].
// A new controller can't be left open by forgetting an attribute.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddPolicy(Policies.CanManageUsers, policy => policy.RequireRole(Roles.Owner, Roles.Admin))
    .AddPolicy(Policies.CanManageBilling, policy => policy.RequireRole(Roles.Owner))
    .AddPolicy(Policies.PlatformAdmin, policy => policy.RequireClaim(Policies.PlatformAdminClaim, "true"));

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();

// One log line per request: method, path (no query string, so nothing sensitive), status code and time taken.
// Uses the host's own logger, not the static bootstrap logger (which only writes to the console).
app.UseSerilogRequestLogging(options =>
{
    options.Logger = app.Services.GetRequiredService<Serilog.ILogger>();

    // This line is written after the request is finished, outside the per-request log scope, so the tenant is added here.
    options.EnrichDiagnosticContext = (diagnostics, http) =>
    {
        if (http.User.FindFirst(JwtTokenService.TenantIdClaim)?.Value is { } tenantId)
        {
            diagnostics.Set("TenantId", tenantId);
            diagnostics.Set("UserId", http.User.UserId());
        }
    };
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();

    // Convenient while developing. A real deployment would run migrations as a separate step.
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (db.Database.IsSqlServer())
    {
        await db.Database.MigrateAsync();
    }
}

await RoleSeeder.SeedAsync(app.Services);

// Sample organisations and users for trying the API. Never in production: it needs the Development environment AND the setting.
if (app.Environment.IsDevelopment() && app.Configuration.GetValue(DemoDataSeeder.ConfigKey, false))
{
    await DemoDataSeeder.SeedAsync(app.Services);
}

app.UseAuthentication();
app.UseMiddleware<TenantLogContextMiddleware>();
app.UseMiddleware<SaaSPlatform.Api.RateLimiting.TenantPlanMiddleware>();
app.UseRateLimiter();
app.UseMiddleware<SaaSPlatform.Api.Usage.UsageCountingMiddleware>(); // after the limiter: refused calls are not counted
app.UseAuthorization();

app.MapControllers();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains(HealthCheckResponse.ReadyTag),
    ResponseWriter = HealthCheckResponse.WriteAsync,
}).AllowAnonymous();

app.Run();

// Makes the entry point visible to WebApplicationFactory in the integration tests.
public partial class Program;
