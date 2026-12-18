using Hangfire;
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
using SaaSPlatform.Infrastructure.Identity;
using SaaSPlatform.Infrastructure.Jobs;

var builder = WebApplication.CreateBuilder(args);

// Enums travel as text ("Done"), not numbers, so requests and responses are readable.
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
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

app.UseExceptionHandler();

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

app.UseAuthentication();
app.UseMiddleware<SaaSPlatform.Api.RateLimiting.TenantPlanMiddleware>();
app.UseRateLimiter();
app.UseMiddleware<SaaSPlatform.Api.Usage.UsageCountingMiddleware>(); // after the limiter: refused calls are not counted
app.UseAuthorization();

app.MapControllers();

// "Live" only says the process is running. A "ready" check for SQL Server and Redis comes in the last step.
app.MapHealthChecks("/health/live").AllowAnonymous();

if (builder.Configuration.GetValue("Hangfire:Enabled", true))
{
    // Hangfire keeps the schedules in SQL Server. A dashboard is not exposed on purpose: it would need its own login.
    RecurringJobs.Register(app.Services.GetRequiredService<IRecurringJobManager>());
}

app.Run();

// Makes the entry point visible to WebApplicationFactory in the integration tests.
public partial class Program;
