using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SaaSPlatform.Core;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Identity;

namespace SaaSPlatform.Infrastructure.Tenants;

public enum SignupStatus
{
    Created,
    OrganisationNameTaken,
    EmailTaken,
    InvalidUser,
}

public sealed record SignupResult(SignupStatus Status, Tenant? Tenant = null, IReadOnlyList<string>? Errors = null);

/// <summary>Creates a new organisation (tenant) and its first user, the Owner.</summary>
public class SignupService(AppDbContext db, UserManager<AppUser> users, TimeProvider clock)
{
    public async Task<SignupResult> SignUpAsync(string organisationName, string email, string password, CancellationToken ct = default)
    {
        var tenant = Tenant.Create(organisationName, clock.GetUtcNow());

        // Quick checks first, for friendly error messages. The unique index on Slug is the real guard.
        if (await db.Tenants.AnyAsync(t => t.Slug == tenant.Slug, ct))
        {
            return new SignupResult(SignupStatus.OrganisationNameTaken);
        }

        if (await users.FindByEmailAsync(email) is not null)
        {
            return new SignupResult(SignupStatus.EmailTaken);
        }

        // One transaction for the tenant, the user and the role. UserManager saves through the same DbContext,
        // so it joins this transaction. If any part fails, nothing is saved: no tenant without an owner.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        db.Tenants.Add(tenant);
        await db.SaveChangesAsync(ct);

        var owner = new AppUser { UserName = email, Email = email, TenantId = tenant.Id };
        var created = await users.CreateAsync(owner, password);
        if (!created.Succeeded)
        {
            // A weak password, for example. Disposing the transaction without committing rolls the tenant back.
            return new SignupResult(SignupStatus.InvalidUser, Errors: created.Errors.Select(e => e.Description).ToList());
        }

        var role = await users.AddToRoleAsync(owner, Roles.Owner);
        if (!role.Succeeded)
        {
            throw new InvalidOperationException("Could not give the new user the Owner role. Are the roles seeded?");
        }

        await transaction.CommitAsync(ct);
        return new SignupResult(SignupStatus.Created, tenant);
    }
}
