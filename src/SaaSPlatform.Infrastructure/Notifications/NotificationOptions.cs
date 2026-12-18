namespace SaaSPlatform.Infrastructure.Notifications;

public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>Off by default, so the API runs without DistributedNotificationService. Emails are then written to the log.</summary>
    public bool Enabled { get; set; }

    /// <summary>Where DistributedNotificationService is running, for example http://localhost:8080.</summary>
    public string BaseUrl { get; set; } = "http://localhost:8080";

    /// <summary>The wait before the first retry of a failed call. Each next retry waits twice as long.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(1);
}
