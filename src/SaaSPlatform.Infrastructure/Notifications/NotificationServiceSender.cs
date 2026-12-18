using System.Net.Http.Json;
using SaaSPlatform.Core.Notifications;

namespace SaaSPlatform.Infrastructure.Notifications;

/// <summary>
/// Sends the email by calling POST /api/notifications on DistributedNotificationService (Project 1).
/// Retries on network errors and 5xx answers are added to the HttpClient in DependencyInjection (Polly).
/// </summary>
public sealed class NotificationServiceSender(HttpClient http) : INotificationSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        using var request = new HttpRequestMessage(HttpMethod.Post, "api/notifications")
        {
            Content = JsonContent.Create(new
            {
                channel = 1, // Email
                recipient = message.Recipient,
                userId = message.UserId,
                category = "transactional", // always delivered, even if the user opted out of marketing
                subject = message.Subject,
                body = message.Body,
            }),
        };

        // The service remembers this key, so a retry after a timeout cannot send the email twice.
        request.Headers.Add("Idempotency-Key", message.IdempotencyKey);

        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode(); // throws on 4xx/5xx
    }
}
