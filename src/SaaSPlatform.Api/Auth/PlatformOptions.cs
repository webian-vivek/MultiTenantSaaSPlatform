namespace SaaSPlatform.Api.Auth;

/// <summary>
/// Who runs the platform. A user whose email is in <see cref="AdminEmails"/> gets the <c>platform_admin</c> claim in their login token,
/// which the <c>PlatformAdmin</c> policy checks. Being the Owner of a tenant gives no such access.
/// Sign up with that email yourself before the API is public, because anyone could otherwise register it first.
/// </summary>
public sealed class PlatformOptions
{
    public const string SectionName = "Platform";

    public string[] AdminEmails { get; set; } = [];
}
