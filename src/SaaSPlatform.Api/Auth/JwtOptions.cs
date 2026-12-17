namespace SaaSPlatform.Api.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; init; } = "SaaSPlatform";
    public string Audience { get; init; } = "SaaSPlatform";

    /// <summary>At least 32 characters. Set it with user-secrets or an environment variable, never in a committed file.</summary>
    public string SigningKey { get; init; } = string.Empty;

    public int LifetimeMinutes { get; init; } = 60;
}
