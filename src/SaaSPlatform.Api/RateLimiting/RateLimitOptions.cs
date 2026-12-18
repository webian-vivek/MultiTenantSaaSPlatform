namespace SaaSPlatform.Api.RateLimiting;

/// <summary>How many calls a minute each kind of caller may make. The limit belongs to the tenant, not to a user or token.</summary>
public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimiting";

    public int FreePerMinute { get; set; } = 60;

    public int ProPerMinute { get; set; } = 600;

    /// <summary>Callers without a token (sign-up, login), counted per IP address. Slows down password guessing.</summary>
    public int AnonymousPerMinute { get; set; } = 30;
}
