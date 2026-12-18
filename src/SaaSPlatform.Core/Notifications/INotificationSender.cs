namespace SaaSPlatform.Core.Notifications;

/// <summary>
/// Sends an email. The real one calls DistributedNotificationService (Project 1) over HTTP.
/// Tests use a fake, and local development without that service just logs the email.
/// Implementations must throw if the email could not be sent.
/// </summary>
public interface INotificationSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
