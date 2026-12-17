using SaaSPlatform.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapControllers();

// "Live" only says the process is running. A "ready" check for SQL Server and Redis comes in the last step.
app.MapHealthChecks("/health/live");

app.Run();

// Makes the entry point visible to WebApplicationFactory in the integration tests.
public partial class Program;
