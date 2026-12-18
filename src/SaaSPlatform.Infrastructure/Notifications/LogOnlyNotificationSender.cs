using Microsoft.Extensions.Logging;
using SaaSPlatform.Core.Notifications;

namespace SaaSPlatform.Infrastructure.Notifications;

/// <summary>
/// Used when Notifications:Enabled is false. It writes the email to the log instead of sending it,
/// so you can copy an invitation code from the console while running only this project.
/// </summary>
public sealed class LogOnlyNotificationSender(ILogger<LogOnlyNotificationSender> logger) : INotificationSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        logger.LogInformation("Email not sent (notifications are off). To: {Recipient}. Subject: {Subject}. Body: {Body}",
            message.Recipient, message.Subject, message.Body);
        return Task.CompletedTask;
    }
}
