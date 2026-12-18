using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SaaSPlatform.Core.Notifications;
using SaaSPlatform.Core.Tenants;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Identity;

namespace SaaSPlatform.Infrastructure.Tenants;

public enum InviteStatus
{
    Created,
    UnknownRole,
    OnlyOwnerCanInviteOwners,
    EmailAlreadyRegistered,
    AlreadyInvited,
    PlanLimitReached,
}

public sealed record InviteResult(InviteStatus Status, Invitation? Invitation = null, bool EmailSent = false, TenantUsage? Usage = null);

public enum AcceptStatus
{
    Accepted,

    /// <summary>Unknown, expired or already used. One answer for all three, so the response reveals nothing.</summary>
    InvalidInvitation,
    EmailAlreadyRegistered,
    InvalidPassword,
}

public sealed record AcceptResult(AcceptStatus Status, Invitation? Invitation = null, IReadOnlyList<string>? Errors = null);

/// <summary>Invites people to the current tenant by email, and turns an accepted invitation into a user.</summary>
public class InvitationService(
    AppDbContext db,
    UserManager<AppUser> users,
    PlanService plans,
    INotificationSender sender,
    TimeProvider clock,
    ILogger<InvitationService> logger)
{
    public async Task<InviteResult> InviteAsync(string actorRole, string actorUserId, string email, string role, CancellationToken ct = default)
    {
        var rule = RoleRules.CanInvite(actorRole, role);
        if (rule != RoleRuleResult.Allowed)
        {
            return new InviteResult(rule == RoleRuleResult.UnknownRole ? InviteStatus.UnknownRole : InviteStatus.OnlyOwnerCanInviteOwners);
        }

        var normalisedEmail = email.Trim().ToLowerInvariant();
        var now = clock.GetUtcNow();

        // Email is the login name and is unique across all tenants, so someone already registered anywhere can't be invited.
        if (await users.FindByEmailAsync(normalisedEmail) is not null)
        {
            return new InviteResult(InviteStatus.EmailAlreadyRegistered);
        }

        var sameEmail = await db.Invitations.Where(i => i.Email == normalisedEmail && i.AcceptedAt == null).ToListAsync(ct);
        if (sameEmail.Any(i => i.IsPending(now)))
        {
            return new InviteResult(InviteStatus.AlreadyInvited);
        }

        var usage = await plans.GetUsageAsync(ct);
        if (!usage.CanAddUser)
        {
            return new InviteResult(InviteStatus.PlanLimitReached, Usage: usage);
        }

        var (token, hash) = InviteTokens.Create();
        var invitation = new Invitation
        {
            Id = Guid.CreateVersion7(now),
            Email = normalisedEmail,
            Role = role,
            TokenHash = hash,
            InvitedByUserId = actorUserId,
            CreatedAt = now,
            ExpiresAt = now.AddDays(Invitation.ValidDays),
        };
        db.Invitations.Add(invitation); // TenantId is stamped on save
        await db.SaveChangesAsync(ct);

        // The invitation is saved first. If the email can't be sent (even after the retries on the HTTP client),
        // the invitation still exists and the caller is told, instead of losing the invitation.
        var emailSent = await TrySendAsync(invitation, token, ct);
        return new InviteResult(InviteStatus.Created, invitation, emailSent);
    }

    public async Task<IReadOnlyList<Invitation>> ListOpenAsync(CancellationToken ct = default)
    {
        var open = await db.Invitations.Where(i => i.AcceptedAt == null).ToListAsync(ct);
        return open.OrderBy(i => i.CreatedAt).ToList();
    }

    public async Task<bool> RevokeAsync(Guid id, CancellationToken ct = default)
    {
        var invitation = await db.Invitations.FirstOrDefaultAsync(i => i.Id == id && i.AcceptedAt == null, ct);
        if (invitation is null)
        {
            return false;
        }

        db.Invitations.Remove(invitation);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<AcceptResult> AcceptAsync(string token, string password, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var hash = InviteTokens.Hash(token);

        // The one deliberate IgnoreQueryFilters in the app. The person accepting has no login yet, so there is no current
        // tenant and the filter would hide every invitation. The secret token is what proves which invitation is theirs,
        // and its tenant is then taken from the invitation itself.
        var invitation = await db.Invitations.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.TokenHash == hash, ct);
        if (invitation is null || !invitation.IsPending(now))
        {
            return new AcceptResult(AcceptStatus.InvalidInvitation);
        }

        if (await users.FindByEmailAsync(invitation.Email) is not null)
        {
            return new AcceptResult(AcceptStatus.EmailAlreadyRegistered);
        }

        // One transaction: the user, the role and "invitation used" are saved together or not at all.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var user = new AppUser
        {
            UserName = invitation.Email,
            Email = invitation.Email,
            EmailConfirmed = true, // they received the code at this address
            TenantId = invitation.TenantId,
        };
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            return new AcceptResult(AcceptStatus.InvalidPassword, Errors: created.Errors.Select(e => e.Description).ToList());
        }

        var role = await users.AddToRoleAsync(user, invitation.Role);
        if (!role.Succeeded)
        {
            throw new InvalidOperationException($"Could not give the new user the {invitation.Role} role. Are the roles seeded?");
        }

        invitation.AcceptedAt = now;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return new AcceptResult(AcceptStatus.Accepted, invitation);
    }

    private async Task<bool> TrySendAsync(Invitation invitation, string token, CancellationToken ct)
    {
        var body =
            $"You have been invited to join an organisation as {invitation.Role}.\n\n" +
            $"Invitation code: {token}\n\n" +
            "To accept, send the code and the password you want to use to POST /api/auth/accept-invite.\n" +
            $"The invitation expires on {invitation.ExpiresAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.";

        try
        {
            // The idempotency key makes a retry after a timeout safe: the notification service sends the email only once.
            await sender.SendAsync(
                new EmailMessage(invitation.Email, invitation.Id.ToString(), "You have been invited", body, $"invitation-{invitation.Id}"),
                ct);
            return true;
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "The invitation {InvitationId} was saved, but its email could not be sent.", invitation.Id);
            return false;
        }
    }
}
