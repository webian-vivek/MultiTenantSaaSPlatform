namespace SaaSPlatform.Infrastructure.Jobs;

/// <summary>Tells a tenant's owners that their Pro plan ended. It must never stop the downgrade itself.</summary>
public interface IExpiryNotifier
{
    Task NotifyExpiredAsync(Guid tenantId, DateTimeOffset expiredAt, CancellationToken ct = default);
}
