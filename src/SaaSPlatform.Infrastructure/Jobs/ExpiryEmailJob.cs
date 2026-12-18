using Microsoft.EntityFrameworkCore;
using SaaSPlatform.Core;
using SaaSPlatform.Core.Notifications;
using SaaSPlatform.Infrastructure.Data;
using SaaSPlatform.Infrastructure.Identity;

namespace SaaSPlatform.Infrastructure.Jobs;

/// <summary>
/// Emails every Owner of a tenant that the Pro plan ended. It is its own job, separate from the downgrade, so Hangfire can
/// retry it on its own when the notification service is down, without touching the plan again.
/// </summary>
public class ExpiryEmailJob(AppDbContext db, INotificationSender sender)
{
    public async Task SendAsync(Guid tenantId, DateTimeOffset expiredAt, CancellationToken ct = default)
    {
        // Users have no query filter (login must work without a tenant), so the tenant is named here.
        var owners = await (
            from user in db.Users
            join userRole in db.UserRoles on user.Id equals userRole.UserId
            join role in db.Roles on userRole.RoleId equals role.Id
            where user.TenantId == tenantId && role.Name == Roles.Owner && user.Email != null
            select new { user.Id, user.Email }).ToListAsync(ct);

        var failed = 0;
        foreach (var owner in owners)
        {
            try
            {
                // The key is the same on every retry, so an owner who already got the email is not emailed twice.
                var key = $"plan-expired-{tenantId:N}-{expiredAt.ToUnixTimeSeconds()}-{owner.Id}";
                await sender.SendAsync(
                    new EmailMessage(
                        owner.Email!,
                        owner.Id,
                        "Your Pro plan has ended",
                        "Your Pro plan was not renewed, so your workspace is back on the Free plan. Renew to get your Pro limits back.",
                        key),
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
            }
        }

        // Try everyone first, then fail, so one bad address doesn't stop the others. Hangfire retries the whole job.
        if (failed > 0)
        {
            throw new HttpRequestException($"{failed} of {owners.Count} expiry emails could not be sent.");
        }
    }
}
