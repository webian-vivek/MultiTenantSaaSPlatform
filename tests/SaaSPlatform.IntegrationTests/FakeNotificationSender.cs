using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using SaaSPlatform.Core.Notifications;

namespace SaaSPlatform.IntegrationTests;

/// <summary>Stands in for DistributedNotificationService: remembers every email, and can be told to fail.</summary>
public sealed partial class FakeNotificationSender : INotificationSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public IReadOnlyCollection<EmailMessage> Sent => _sent;

    /// <summary>When true, sending throws, like the real sender does when the service is down.</summary>
    public bool Fail { get; set; }

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (Fail)
        {
            throw new HttpRequestException("The notification service is down.");
        }

        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    /// <summary>The invitation code inside an invitation email.</summary>
    public static string TokenIn(EmailMessage email)
    {
        ArgumentNullException.ThrowIfNull(email);
        return CodePattern().Match(email.Body).Groups[1].Value;
    }

    [GeneratedRegex(@"Invitation code: (\S+)")]
    private static partial Regex CodePattern();
}
