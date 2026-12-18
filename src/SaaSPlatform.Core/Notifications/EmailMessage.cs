namespace SaaSPlatform.Core.Notifications;

/// <summary>One email to send. The idempotency key makes sending it twice harmless (see INotificationSender).</summary>
public sealed record EmailMessage(string Recipient, string UserId, string Subject, string Body, string IdempotencyKey);
