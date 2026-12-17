using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Identity;
using SaaSPlatform.Infrastructure.Tenants;

namespace SaaSPlatform.Infrastructure;

public static class DependencyInjection
{
    // Registers everything the Infrastructure project provides, so Program.cs stays short.
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Connection string 'Default' is missing.");

        services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));
        services.AddScoped<SignupService>();

        // AddIdentityCore (not AddIdentity) because this is an API with JWT tokens: no cookies, no login pages.
        services.AddIdentityCore<AppUser>(options =>
            {
                // Email is the login name, so it must be unique across all tenants.
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 8;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager(); // gives CheckPasswordSignInAsync, which counts failed attempts and locks the account

        return services;
    }
}
