using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SaaSPlatform.Core.Billing;
using SaaSPlatform.Core.Projects;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Core.Usage;
using SaaSPlatform.Infrastructure.Identity;

namespace SaaSPlatform.Infrastructure.Data;

/// <summary>
/// One DbContext for the tenants, the Identity tables (AspNetUsers, AspNetRoles and so on), projects and tasks.
/// Sharing one context means sign-up can create the tenant and its Owner in a single transaction.
///
/// This class is where tenant isolation happens:
///   1. A global query filter on every tenant-owned table adds "WHERE TenantId = current tenant" to every query.
///   2. SaveChanges stamps the current tenant on every new row, and refuses to change a row's tenant.
/// </summary>
public class AppDbContext(DbContextOptions<AppDbContext> options, ITenantProvider tenantProvider)
    : IdentityDbContext<AppUser>(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<Invitation> Invitations => Set<Invitation>();

    public DbSet<ProcessedWebhookEvent> ProcessedWebhookEvents => Set<ProcessedWebhookEvent>();

    public DbSet<TenantDailyUsage> TenantDailyUsage => Set<TenantDailyUsage>();

    public DbSet<TaskItem> Tasks => Set<TaskItem>();

    // The filters below read this property. EF Core turns it into a query parameter and reads it again for every query,
    // so each request is filtered by its own tenant, even though the model is built only once.
    // With no tenant (Guid.Empty) the filter matches nothing, so a missing tenant can never leak data.
    private Guid CurrentTenantId => tenantProvider.TenantId ?? Guid.Empty;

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

            entity.Property(t => t.RazorpaySubscriptionId).HasMaxLength(100);

            // Webhooks find their tenant by this id, so it must be unique. (Many tenants may have none.)
            entity.HasIndex(t => t.RazorpaySubscriptionId).IsUnique();
        });

        // Not tenant-owned and not filtered: webhooks arrive with no tenant, and the event id alone decides "seen before".
        builder.Entity<ProcessedWebhookEvent>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(ProcessedWebhookEvent.MaxIdLength);
            entity.Property(e => e.EventName).HasMaxLength(100).IsRequired();
        });

        // Many users belong to one tenant.
        // Restrict: a tenant can't be deleted while it still has users, so no account is left pointing at nothing.
        // AppUser is deliberately NOT filtered: login must find a user by email before any tenant is known.
        builder.Entity<AppUser>()
            .HasOne(u => u.Tenant)
            .WithMany()
            .HasForeignKey(u => u.TenantId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<Project>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Name).HasMaxLength(Project.MaxNameLength).IsRequired();
            entity.Property(p => p.Description).HasMaxLength(1000);
            entity.HasIndex(p => p.TenantId);

            entity.HasOne<Tenant>().WithMany().HasForeignKey(p => p.TenantId).OnDelete(DeleteBehavior.Restrict);

            // Deleting a project deletes its tasks.
            entity.HasMany(p => p.Tasks).WithOne(t => t.Project).HasForeignKey(t => t.ProjectId).OnDelete(DeleteBehavior.Cascade);

            entity.HasQueryFilter(p => p.TenantId == CurrentTenantId);
        });

        // One row per tenant per day. Not filtered: the hourly job that saves usage has no current tenant.
        builder.Entity<TenantDailyUsage>(entity =>
        {
            entity.HasKey(u => new { u.TenantId, u.Day });
            entity.HasOne<Tenant>().WithMany().HasForeignKey(u => u.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Invitation>(entity =>
        {
            entity.HasKey(i => i.Id);
            entity.Property(i => i.Email).HasMaxLength(320).IsRequired();
            entity.Property(i => i.Role).HasMaxLength(20).IsRequired();
            entity.Property(i => i.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(i => i.InvitedByUserId).HasMaxLength(450).IsRequired();
            entity.HasIndex(i => i.TenantId);

            // Accepting looks the invitation up by this hash, and two invitations must never share one.
            entity.HasIndex(i => i.TokenHash).IsUnique();

            entity.HasOne<Tenant>().WithMany().HasForeignKey(i => i.TenantId).OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(i => i.TenantId == CurrentTenantId);
        });

        builder.Entity<TaskItem>(entity =>
        {
            entity.ToTable("Tasks");
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Title).HasMaxLength(TaskItem.MaxTitleLength).IsRequired();
            entity.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            entity.HasIndex(t => t.TenantId);

            entity.HasOne<Tenant>().WithMany().HasForeignKey(t => t.TenantId).OnDelete(DeleteBehavior.Restrict);

            entity.HasQueryFilter(t => t.TenantId == CurrentTenantId);
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampAndGuardTenant();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        base.ConfigureConventions(configurationBuilder);

        // Only the integration tests use SQLite, and SQLite can't sort or compare a DateTimeOffset in SQL.
        // Storing it as a number there fixes that. SQL Server keeps its normal datetimeoffset column.
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
        }
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampAndGuardTenant();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void StampAndGuardTenant()
    {
        foreach (var entry in ChangeTracker.Entries<ITenantEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                // Whatever TenantId the caller set is replaced, so a row can only ever be created in the caller's own tenant.
                // No tenant means no safe place to put the row, so refuse instead of guessing.
                entry.Entity.TenantId = tenantProvider.TenantId
                    ?? throw new InvalidOperationException("Cannot save a tenant-owned row without a current tenant.");
            }
            else if (entry.State == EntityState.Modified && entry.Property(nameof(ITenantEntity.TenantId)).IsModified)
            {
                throw new InvalidOperationException("A row cannot be moved to another tenant.");
            }
        }
    }
}
