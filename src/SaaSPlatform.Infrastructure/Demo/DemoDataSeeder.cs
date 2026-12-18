using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SaaSPlatform.Core;
using SaaSPlatform.Core.Projects;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Identity;
using SaaSPlatform.Infrastructure.Tenants;
using TaskStatus = SaaSPlatform.Core.Projects.TaskStatus;

namespace SaaSPlatform.Infrastructure.Demo;

/// <summary>
/// Creates sample organisations and users so the API can be tried at once, without signing up by hand.
/// Only for local development: Program.cs runs it only in the Development environment and only when DemoData:Enabled is true.
/// It is safe to run on every start: anything that already exists is left alone.
/// </summary>
public static class DemoDataSeeder
{
    public const string ConfigKey = "DemoData:Enabled";
    public const string DefaultPassword = "Demo_Passw0rd!";

    public const string OwnerEmail = "owner@demo.test";
    public const string AdminEmail = "admin@demo.test";
    public const string MemberEmail = "member@demo.test";
    public const string OtherOwnerEmail = "owner@globex.test";
    public const string PlatformAdminEmail = "platform@demo.test";

    public static async Task SeedAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("DemoDataSeeder");
        var password = sp.GetRequiredService<IConfiguration>()["DemoData:Password"] is { Length: > 0 } p ? p : DefaultPassword;

        var (acmeId, acmeIsNew) = await EnsureTenantWithOwnerAsync(sp, "Demo Organisation", OwnerEmail, password, ct);
        await AddUserAsync(sp, acmeId, AdminEmail, Roles.Admin, password);
        await AddUserAsync(sp, acmeId, MemberEmail, Roles.Member, password);
        if (acmeIsNew)
        {
            await AddProjectsAsync(sp, acmeId, ("Website", ["Design homepage", "Write copy", "Launch"]), ("Mobile app", ["Pick a framework"]), ct);
        }

        // A second organisation, to try tenant isolation: its owner must not see the first one's data.
        var (globexId, globexIsNew) = await EnsureTenantWithOwnerAsync(sp, "Globex Demo", OtherOwnerEmail, password, ct);
        if (globexIsNew)
        {
            await AddProjectsAsync(sp, globexId, ("Secret plans", ["Only Globex should see this"]), ct: ct);
        }

        // The platform owner for the /api/admin endpoints (the address is also in Platform:AdminEmails in appsettings.Development.json).
        await EnsureTenantWithOwnerAsync(sp, "Platform HQ", PlatformAdminEmail, password, ct);

        logger.LogInformation("Demo data is ready. Log in as {Owner}, {Admin} or {Member} (password: {Password}).", OwnerEmail, AdminEmail, MemberEmail, password);
    }

    /// <summary>Creates the organisation and its Owner if the owner does not exist yet. Returns the tenant id and whether it was just created.</summary>
    private static async Task<(Guid TenantId, bool Created)> EnsureTenantWithOwnerAsync(
        IServiceProvider sp, string name, string email, string password, CancellationToken ct)
    {
        var users = sp.GetRequiredService<UserManager<AppUser>>();
        if (await users.FindByEmailAsync(email) is { } existing)
        {
            return (existing.TenantId, false);
        }

        var result = await sp.GetRequiredService<SignupService>().SignUpAsync(name, email, password, ct);
        return result.Status == SignupStatus.Created
            ? (result.Tenant!.Id, true)
            : throw new InvalidOperationException($"Could not create the demo organisation '{name}': {result.Status} {string.Join(' ', result.Errors ?? [])}");
    }

    private static async Task AddUserAsync(IServiceProvider sp, Guid tenantId, string email, string role, string password)
    {
        var users = sp.GetRequiredService<UserManager<AppUser>>();
        if (await users.FindByEmailAsync(email) is not null)
        {
            return;
        }

        var user = new AppUser { UserName = email, Email = email, TenantId = tenantId };
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded || !(await users.AddToRoleAsync(user, role)).Succeeded)
        {
            throw new InvalidOperationException($"Could not create the demo user {email}.");
        }
    }

    private static async Task AddProjectsAsync(
        IServiceProvider sp, Guid tenantId, (string Name, string[] Tasks) first, (string Name, string[] Tasks)? second = null, CancellationToken ct = default)
    {
        // Projects belong to the tenant of the current request, and there is no request here. So this uses its own DbContext
        // that is told which tenant to use. It is the same stamping rule as always (the tenant comes from the provider, not from the row).
        await using var db = new AppDbContext(sp.GetRequiredService<DbContextOptions<AppDbContext>>(), new FixedTenant(tenantId));
        var now = sp.GetRequiredService<TimeProvider>().GetUtcNow();

        foreach (var (name, tasks) in new[] { first }.Concat(second is { } s ? [s] : []))
        {
            var project = new Project { Id = Guid.NewGuid(), Name = name, Description = $"Sample project: {name}", CreatedAt = now };
            for (var i = 0; i < tasks.Length; i++)
            {
                project.Tasks.Add(new TaskItem
                {
                    Id = Guid.NewGuid(),
                    Title = tasks[i],
                    Status = i == 0 ? TaskStatus.Done : TaskStatus.Todo,
                    CreatedAt = now,
                });
            }

            db.Projects.Add(project);
        }

        await db.SaveChangesAsync(ct);
    }

    private sealed class FixedTenant(Guid tenantId) : ITenantProvider
    {
        public Guid? TenantId => tenantId;
    }
}
