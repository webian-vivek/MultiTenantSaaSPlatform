using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Identity;

namespace SaaSPlatform.Infrastructure.Data;

/// <summary>
/// One DbContext for the tenants, the Identity tables (AspNetUsers, AspNetRoles and so on) and, later, projects and tasks.
/// Sharing one context means sign-up can create the tenant and its Owner in a single transaction.
/// Step 3 adds the tenant query filters here, which is the core of this project.
/// </summary>
public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // Configures the Identity tables. Must run before our own configuration.
        base.OnModelCreating(builder);

        builder.Entity<Tenant>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Name).HasMaxLength(Tenant.MaxNameLength).IsRequired();
            entity.Property(t => t.Slug).HasMaxLength(Tenant.MaxNameLength).IsRequired();
            entity.Property(t => t.Plan).HasConversion<string>().HasMaxLength(20);

            // The database is the final guard against two organisations with the same slug,
            // even if two sign-ups arrive at the same moment.
            entity.HasIndex(t => t.Slug).IsUnique();
        });

        // Many users belong to one tenant.
        // Restrict: a tenant can't be deleted while it still has users, so no account is left pointing at nothing.
        builder.Entity<AppUser>()
            .HasOne(u => u.Tenant)
            .WithMany()
            .HasForeignKey(u => u.TenantId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
